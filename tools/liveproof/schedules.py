#!/usr/bin/env python3
"""Check custom scheduling through HTTP on an empty disposable loopback app."""
import argparse
import copy
import json
import time
from pathlib import Path
from urllib.parse import urlsplit

from client import Plattarr


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--base-url', required=True)
    parser.add_argument('--config-xml', required=True)
    parser.add_argument('--output', required=True)
    args = parser.parse_args()
    assert urlsplit(args.base_url).hostname in ('127.0.0.1', 'localhost', '::1'), 'Loopback required'
    api = Plattarr(args.base_url, config_xml=args.config_xml)
    assert not any(api.get('/api/v3/' + name) for name in ('movie', 'series', 'artist', 'downloadclient', 'indexer')), 'Empty scratch instance required'
    assert not api.get('/api/v3/hygiene/config')['actionsEnabled'], 'Actions must be disabled'
    path = '/api/v3/hygiene/schedules'
    original = api.get(path)
    cleanup = api.get('/api/v3/hygiene/cleanup')['settings']
    content = api.get('/api/v3/hygiene/content/config')
    search_path = '/api/v3/hygiene/search/movies-missing/config'
    search = api.get(search_path)
    checks = []

    def check(name, condition):
        assert condition, name
        checks.append({'name': name, 'passed': True})

    def by_scope(settings, scope):
        return next(row for row in settings['schedules'] if row['scope'] == scope)

    def wait_for(scope, old_time, seconds=18):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            current = by_scope(api.get(path), scope)['nextRunUtc']
            if current != old_time:
                return True
            time.sleep(.25)
        return False

    try:
        check('native defaults and server zone are exposed', len(original['schedules']) == 4 and
              all(row['mode'] == 'native' for row in original['schedules']) and original.get('timeZone'))
        invalid = copy.deepcopy(original)
        by_scope(invalid, 'queue').update(mode='cron', cron='not cron')
        check('invalid cron returns 400 atomically', api.raw('PUT', path, invalid)[0] == 400 and api.get(path) == original)
        invalid = copy.deepcopy(original)
        by_scope(invalid, 'queue').update(mode='interval', intervalSeconds=4)
        check('interval below five seconds is rejected atomically', api.raw('PUT', path, invalid)[0] == 400 and api.get(path) == original)
        invalid = copy.deepcopy(original)
        invalid['schedules'].pop()
        check('partial save cannot erase another schedule', api.raw('PUT', path, invalid)[0] == 400 and api.get(path) == original)

        configured = copy.deepcopy(original)
        for row in configured['schedules']:
            row.update(mode='interval', intervalSeconds=5)
        by_scope(configured, 'queue')['intervalSeconds'] = 3600
        saved = api.put(path, configured)
        check('unchanged save preserves all due times', api.put(path, configured) == saved)
        time.sleep(6)
        check('disabled features do not consume due times', api.get(path) == saved)

        api.put('/api/v3/hygiene/cleanup/settings', {**cleanup, 'enabled': True})
        check('enabling cleanup dispatches and advances a persisted claim', wait_for('cleanup', by_scope(saved, 'cleanup')['nextRunUtc']))
        check('cleanup does not consume queue or content timing', all(by_scope(api.get(path), scope) == by_scope(saved, scope) for scope in ('queue', 'content')))

        enabled = {**content, 'inspectionEnabled': True, 'patterns': '*.exe', 'listType': 'blocklist',
                   'excludedFileNamesSyncEnabled': True, 'excludedFileNames': '*.exe'}
        api.put('/api/v3/hygiene/content/config/1', enabled)
        check('content dispatches through a processed queue refresh', wait_for('content', by_scope(saved, 'content')['nextRunUtc']))
        check('exclusion sync advances its independent timing', wait_for('exclusions', by_scope(saved, 'exclusions')['nextRunUtc']))
        check('content refresh leaves queue timing untouched', by_scope(api.get(path), 'queue') == by_scope(saved, 'queue'))

        configured = copy.deepcopy(original)
        by_scope(configured, 'queue').update(mode='cron', cron='0/5 * * ? * * *')
        cron_saved = api.put(path, configured)
        check('Quartz seconds schedule executes through native queue', wait_for('queue', by_scope(cron_saved, 'queue')['nextRunUtc']))
        commands = api.get('/api/v3/command')
        check('scheduled native commands complete successfully', all(any(command['name'] == name and command['status'] == 'completed' and command['trigger'] == 'scheduled' for command in commands) for name in ('RefreshMonitoredDownloads', 'HygieneCleanup', 'HygieneBlacklistSync')))
        check('automatic checks preserve global action gate and empty journals', not api.get('/api/v3/hygiene/config')['actionsEnabled'] and not api.get('/api/v3/hygiene/cleanup/journal'))

        pacing = copy.deepcopy(search)
        pacing['schedule'].update(enabled=False, intervalMinutes=2)
        check('two-minute proactive pacing round-trips', api.put(search_path, pacing)['schedule']['intervalMinutes'] == 2)
    finally:
        api.put(path, original)
        api.put('/api/v3/hygiene/cleanup/settings', cleanup)
        api.put('/api/v3/hygiene/content/config/1', content)
        api.put(search_path, search)
        Path(args.output).write_text(json.dumps({'checks': checks}, indent=2) + '\n')
    print(json.dumps({'passed': len(checks)}))


if __name__ == '__main__':
    main()
