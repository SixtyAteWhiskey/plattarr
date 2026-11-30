#!/usr/bin/env python3
"""Exercise reporting, health authentication, and loopback-only Hygiene notifications."""
import argparse
import json
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlsplit

from client import Plattarr


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--base-url', required=True)
    parser.add_argument('--config-xml', required=True)
    parser.add_argument('--output', required=True)
    args = parser.parse_args()
    assert urlsplit(args.base_url).hostname in ('127.0.0.1', 'localhost', '::1'), 'Loopback instance required'
    api = Plattarr(args.base_url, config_xml=args.config_xml)
    assert not api.get('/api/v3/notification'), 'Empty disposable notification configuration required'
    checks, received = [], []

    def check(name, condition):
        assert condition, name
        checks.append({'name': name, 'passed': True})

    def anonymous(path):
        request = urllib.request.Request(args.base_url.rstrip('/') + path)
        try:
            with urllib.request.urlopen(request, timeout=20) as response:
                return response.status, response.read()
        except urllib.error.HTTPError as error:
            return error.code, error.read()

    class Handler(BaseHTTPRequestHandler):
        def do_POST(self):
            received.append(json.loads(self.rfile.read(int(self.headers.get('Content-Length', 0)))))
            self.send_response(200)
            self.send_header('Content-Length', '0')
            self.end_headers()

        def log_message(self, *_args):
            pass

    server = ThreadingHTTPServer(('127.0.0.1', 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    notification = None
    try:
        status, body = anonymous('/health')
        check('Anonymous liveness exposes only status', status == 200 and json.loads(body) == {'status': 'alive'})
        status, body = anonymous('/health/ready')
        check('Anonymous readiness exposes only status', status in (200, 503) and set(json.loads(body)) == {'status'})
        for path in ('/health/detailed', '/api/v3/hygiene/health', '/api/v3/hygiene/activity', '/api/v3/hygiene/activity/stats'):
            check('Authentication required: ' + path, anonymous(path)[0] == 401)
        detailed = api.get('/health/detailed')
        check('Authenticated health includes real database and filesystem observations', detailed['database'] == 'ready' and detailed['fileSystem'] == 'ready')
        for hours in (0, 8761):
            check('Invalid statistics timeframe rejected: ' + str(hours), api.raw('GET', f'/api/v3/hygiene/activity/stats?hours={hours}')[0] == 400)
        schema = api.get('/api/v3/notification/schema')
        expected = {'Apprise', 'Discord', 'Gotify', 'Ntfy', 'Notifiarr', 'Pushover', 'Telegram', 'Webhook'}
        providers = {item['implementation']: item for item in schema if item['implementation'] in expected}
        check('All eight Hygiene providers are discoverable and opt out by default', set(providers) == expected and all(item.get('supportsOnHygiene') and not item.get('hygieneEvents') for item in providers.values()))
        notification = providers['Webhook']
        notification.update(name='Disposable Hygiene reporting fixture', hygieneEvents=['SearchTriggered', 'SearchCompleted', 'SearchFailed', 'SeekerCycleCompleted'])
        for key in list(notification):
            if key.startswith('on'):
                notification[key] = False
        for field in notification['fields']:
            if field['name'] == 'url':
                field['value'] = f'http://127.0.0.1:{server.server_port}/events'
        invalid = dict(notification, hygieneEvents=['UnknownFixtureEvent'])
        check('Unknown event subscriptions are rejected', api.raw('POST', '/api/v3/notification', invalid)[0] == 400)
        notification = api.post('/api/v3/notification', notification)
        check('Hygiene subscriptions survive provider storage', api.get('/api/v3/notification/' + str(notification['id']))['hygieneEvents'] == notification['hygieneEvents'])
        search_output = str(Path(args.output).with_name('reporting-search-liveproof.json'))
        run = subprocess.run([sys.executable, str(Path(__file__).with_name('search_cycles.py')), '--base-url', args.base_url,
                              '--config-xml', args.config_xml, '--output', search_output], capture_output=True, text=True, timeout=300)
        Path(args.output).with_name('reporting-search-liveproof.log').write_text(run.stdout + run.stderr)
        check('Native search and dry-run workflow succeeds', run.returncode == 0)
        deadline = time.monotonic() + 20
        while time.monotonic() < deadline:
            events = api.get('/api/v3/hygiene/activity?limit=100')
            if not any(item['notificationStatus'] in ('pending', 'sending') for item in events):
                break
            time.sleep(0.25)
        messages = [item['hygiene'] for item in received if 'hygiene' in item]
        check('Native searches emit selected Hygiene notifications', {'SearchTriggered', 'SearchCompleted'}.issubset({item['eventType'] for item in messages}))
        check('Each observed event is delivered once', len({item['eventId'] for item in messages}) == len(messages))
        allowed = {'eventId', 'eventType', 'title', 'message', 'occurredAt', 'count', 'grabbed', 'upgrades', 'durationSeconds'}
        check('Hygiene payloads contain only the public notification projection', all(set(item).issubset(allowed) and 'Matrix' not in json.dumps(item) and api._key not in json.dumps(item) for item in messages))
        check('Internal event deduplication identities are absent from API responses', all('deduplicationKey' not in item for item in events))
        dry_events = [item for item in events if item['dryRun']]
        check('Dry-run activity is recorded without delivery', bool(dry_events) and all(item['notificationStatus'] == 'skipped' for item in dry_events))
        first_page = api.get('/api/v3/hygiene/activity?limit=2')
        next_page = api.get('/api/v3/hygiene/activity?limit=2&before=' + str(first_page[-1]['id']))
        check('History cursor pages do not repeat entries', bool(next_page) and max(item['id'] for item in next_page) < min(item['id'] for item in first_page))
        live = api.get('/api/v3/hygiene/activity/stats?hours=24')
        all_runs = api.get('/api/v3/hygiene/activity/stats?hours=24&includeDryRun=true')
        check('Statistics exclude dry runs by default', all_runs['events']['total'] > live['events']['total'] and not live['includeDryRun'])
        check('Statistics report completed native search outcomes', live['searches']['total'] > 0 and live['searches']['completed'] > 0)
    finally:
        if notification and notification.get('id'):
            api.delete('/api/v3/notification/' + str(notification['id']))
        server.shutdown()
        Path(args.output).write_text(json.dumps({'checks': checks, 'passed': len(checks)}, indent=2) + '\n')
    print(json.dumps({'passed': len(checks)}))


if __name__ == '__main__':
    main()
