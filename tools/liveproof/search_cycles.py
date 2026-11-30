#!/usr/bin/env python3
"""Verify persistent Hygiene search behavior against a disposable loopback instance."""
import argparse
import json
import tempfile
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

from client import Plattarr

CAPS = b'''<?xml version="1.0"?><caps><server version="1.0" title="Search fixture"/>
<limits max="100" default="100"/><searching><search available="yes" supportedParams="q"/>
<movie-search available="yes" supportedParams="q,imdbid,tmdbid"/></searching>
<categories><category id="2000" name="Movies"><subcat id="2040" name="HD"/></category></categories></caps>'''
EMPTY = b'''<?xml version="1.0"?><rss version="2.0" xmlns:newznab="http://www.newznab.com/DTD/2010/feeds/attributes/">
<channel><title>Disposable search fixture</title><description>Empty search</description><link>http://localhost/</link>
<newznab:response offset="0" total="0"/></channel></rss>'''
SCOPES = ['movies-missing', 'movies-upgrades', 'tv-missing', 'tv-upgrades', 'music-missing', 'music-upgrades']


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--base-url', required=True)
    parser.add_argument('--config-xml', required=True)
    parser.add_argument('--output', required=True)
    args = parser.parse_args()
    assert urlsplit(args.base_url).hostname in ('127.0.0.1', 'localhost', '::1'), 'Loopback instance required'
    api = Plattarr(args.base_url, config_xml=args.config_xml)
    assert not any(api.get('/api/v3/' + name) for name in ('movie', 'series', 'artist', 'downloadclient', 'indexer')), 'Empty scratch instance required'
    checks = []
    state = {'requests': 0, 'fail': False, 'setup': True}

    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            caps = parse_qs(urlsplit(self.path).query).get('t') == ['caps']
            if not caps:
                state['requests'] += 1
            failed = not caps and state['fail']
            body = CAPS if caps else b'synthetic unavailable' if failed else EMPTY
            if not caps and state['setup']:
                item = b'<item><title>The.Matrix.1999.1080p.WEB-DL.x264.FIXTURE</title><guid isPermaLink="false">fixture-search-result</guid><pubDate>Mon, 01 Jan 2024 00:00:00 GMT</pubDate><enclosure url="http://127.0.0.1/fixture.nzb" length="1073741824" type="application/x-nzb"/><newznab:attr name="category" value="2040"/><newznab:attr name="size" value="1073741824"/></item>'
                body = EMPTY.replace(b'</channel>', item + b'</channel>')
            self.send_response(503 if failed else 200)
            self.send_header('Content-Type', 'application/xml')
            self.send_header('Content-Length', str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, *_args):
            pass

    server = ThreadingHTTPServer(('127.0.0.1', 0), Handler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    movie = indexer = root = None
    owned = False

    def check(name, condition):
        assert condition, name
        checks.append({'name': name, 'passed': True})

    def config(dry=False):
        current = api.get('/api/v3/hygiene/search/config')
        current.update(enabled=True, dryRun=dry)
        api.put('/api/v3/hygiene/search/config', current)

    def run():
        return api.run_command('HygieneSearch', scope='movies-missing', seconds=120)

    def preview(dry=False):
        return api.get('/api/v3/hygiene/search/movies-missing/preview?dryRun=' + str(dry).lower())

    try:
        for scope in SCOPES:
            setting = api.get(f'/api/v3/hygiene/search/{scope}/config')
            setting['schedule'].update(enabled=False, intervalMinutes=1440)
            api.put(f'/api/v3/hygiene/search/{scope}/config', setting)
        owned = True
        # Complete a disabled native run to give the scheduler a current last-run
        # time. Otherwise an old disposable database can start a scheduled search
        # between the preview and explicit command assertions below.
        api.run_command('MissingMoviesSearch')
        for dry in (False, True):
            if preview(dry)['searched'] > 0:
                api.post('/api/v3/hygiene/search/movies-missing/reset?dryRun=' + str(dry).lower(), {})
        config(True)
        with tempfile.TemporaryDirectory(prefix='plattarr-search-proof-') as folder:
            root = api.post('/api/v3/rootfolder', {'path': folder})
            schema = api.get('/api/v3/indexer/schema')
            indexer = next(item for item in schema if item.get('implementation') == 'Newznab' and item.get('name') == 'Generic Newznab')
            indexer.update(name='Disposable search fixture', enable=True, enableRss=False, enableAutomaticSearch=True, enableInteractiveSearch=True)
            for field in indexer['fields']:
                if field['name'] == 'baseUrl':
                    field['value'] = f'http://127.0.0.1:{server.server_port}'
                elif field['name'] == 'apiPath':
                    field['value'] = '/api'
                elif field['name'] == 'apiKey':
                    field['value'] = 'disposable-fixture-key'
            indexer = api.post('/api/v3/indexer', indexer)
            state['setup'] = False
            matches = api.get('/api/v3/movie/lookup?term=tmdb%3A603')
            metadata = next(item for item in matches if item.get('tmdbId') == 603)
            metadata.update(rootFolderPath=folder, qualityProfileId=api.get('/api/v3/qualityprofile')[0]['id'], monitored=True, minimumAvailability='announced', addOptions={'searchForMovie': False})
            movie = api.post('/api/v3/movie', metadata)
            setting = api.get('/api/v3/hygiene/search/movies-missing/config')
            setting['schedule'].update(enabled=True, intervalMinutes=1440, activeDownloadLimit=0, recentGrabHours=0)
            setting['policy'].update(minimumCycleHours=24, restNoGrabItems=True)
            api.put('/api/v3/hygiene/search/movies-missing/config', setting)
            # Other disabled scopes can finish scheduled startup runs while this
            # scope is previewed. Compare this scope's history, not unrelated jobs.
            before = api.get('/api/v3/hygiene/search/history?scope=movies-missing')
            view = preview()
            check('preview-selects-the-native-movie', view['next'][0]['itemId'] == movie['id'])
            check('preview-does-not-write-history', api.get('/api/v3/hygiene/search/history?scope=movies-missing') == before)
            start_queries = state['requests']
            run()
            check('dry-run-sends-no-indexer-queries', state['requests'] == start_queries)
            check('dry-run-has-independent-progress', preview(True)['searched'] == 1 and preview()['searched'] == 0)
            config(False)
            run()
            history = api.get('/api/v3/hygiene/search/history?scope=movies-missing')
            check('live-search-observes-empty-indexer-result', state['requests'] > start_queries and history[0]['outcome'] == 'no-grab')
            check('live-search-records-same-preview-unit', history[0]['itemId'] == view['next'][0]['itemId'])
            after_queries = state['requests']
            run()
            waiting = preview()
            check('completed-cycle-or-cooldown-waits-without-querying', state['requests'] == after_queries and waiting['remaining'] == 0 and
                  any(item['itemId'] == movie['id'] and item['reason'] in ('searched-this-cycle', 'searched-recently') for item in waiting['excluded']))
            setting['policy']['minimumCycleHours'] = 0
            api.put('/api/v3/hygiene/search/movies-missing/config', setting)
            for _ in range(2):
                if preview()['searched'] > 0:
                    api.post('/api/v3/hygiene/search/movies-missing/reset', {})
                run()
            api.post('/api/v3/hygiene/search/movies-missing/reset', {})
            check('three-misses-create-a-rest', preview()['resting'] == 1)
            setting['policy']['restNoGrabItems'] = False
            api.put('/api/v3/hygiene/search/movies-missing/config', setting)
            state['fail'] = True
            run()
            history = api.get('/api/v3/hygiene/search/history?scope=movies-missing')
            check('indexer-failure-is-not-a-no-grab-result', history[0]['outcome'] == 'failed' and history[0]['reason'] == 'indexer-search-failed')
            setting['policy']['restNoGrabItems'] = True
            api.put('/api/v3/hygiene/search/movies-missing/config', setting)
            api.post('/api/v3/hygiene/search/movies-missing/reset', {})
            check('failed-search-does-not-extend-rest', preview()['resting'] == 0)
            invalid = json.loads(json.dumps(setting))
            invalid['policy']['strategy'] = 'invalid'
            check('invalid-selection-rejected', api.raw('PUT', '/api/v3/hygiene/search/movies-missing/config', invalid)[0] == 400)
            check('unknown-scope-rejected', api.raw('GET', '/api/v3/hygiene/search/unknown/preview')[0] == 400)
            check('zero-limits-round-trip', api.get('/api/v3/hygiene/search/movies-missing/config')['schedule']['activeDownloadLimit'] == 0)
    finally:
        if owned:
            current = api.get('/api/v3/hygiene/search/config')
            current['enabled'] = False
            api.put('/api/v3/hygiene/search/config', current)
            for scope in SCOPES:
                setting = api.get(f'/api/v3/hygiene/search/{scope}/config')
                setting['schedule']['enabled'] = False
                api.put(f'/api/v3/hygiene/search/{scope}/config', setting)
        for resource, item in [('movie', movie), ('indexer', indexer), ('rootfolder', root)]:
            if item and item.get('id'):
                api.delete(f'/api/v3/{resource}/{item["id"]}')
        server.shutdown()
        server.server_close()
        Path(args.output).write_text(json.dumps({'checks': checks, 'passed': len(checks)}, indent=2))
    print(json.dumps({'passed': len(checks)}))


if __name__ == '__main__':
    main()
