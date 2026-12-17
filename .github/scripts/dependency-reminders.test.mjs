import test from 'node:test';
import assert from 'node:assert/strict';
import {
    alertFingerprint,
    buildUrgentAlertsPayload,
    buildWeeklyDigestPayload,
    filterAlertsToNotify,
    flattenPaginatedPages,
    postToSlack,
} from './dependency-reminders.mjs';

const makeAlert = (overrides = {}) => ({
    number: 10,
    state: 'open',
    created_at: '2026-04-01T10:00:00Z',
    html_url: 'https://github.com/org/repo/security/dependabot/10',
    dependency: {
        package: { name: 'Example.Pkg' },
        manifest_path: 'Apps/Example/Example.csproj',
    },
    security_vulnerability: { severity: 'high' },
    security_advisory: {
        cve_id: 'CVE-2026-0001',
        ghsa_id: 'GHSA-xxxx-yyyy-zzzz',
        summary: 'Synthetic vulnerability <summary> & details',
    },
    ...overrides,
});

test('flattenPaginatedPages combines multi-page slurped arrays', () => {
    const pages = [[makeAlert({ number: 1 })], [makeAlert({ number: 2 }), makeAlert({ number: 3 })]];
    const flat = flattenPaginatedPages(pages);
    assert.deepEqual(
        flat.map((a) => a.number),
        [1, 2, 3],
    );
    assert.deepEqual(flattenPaginatedPages([]), []);
});

test('filterAlertsToNotify handles severity filtering, deduplication, reopen, and elevation', () => {
    const highAlert = makeAlert({ number: 1, security_vulnerability: { severity: 'high' } });
    const mediumAlert = makeAlert({ number: 2, security_vulnerability: { severity: 'medium' } });
    const closedAlert = makeAlert({ number: 3, state: 'fixed', security_vulnerability: { severity: 'critical' } });

    // First run: only open high/critical alerts notified
    const run1 = filterAlertsToNotify([highAlert, mediumAlert, closedAlert], []);
    assert.deepEqual(run1.toNotify.map((a) => a.number), [1]);
    assert.equal(run1.stateChanged, true);

    // Second run: already notified -> skipped
    const run2 = filterAlertsToNotify([highAlert], run1.nextFingerprints);
    assert.deepEqual(run2.toNotify, []);
    assert.equal(run2.stateChanged, false);

    // Severity elevated from high -> critical -> notified again
    const elevated = makeAlert({ number: 1, security_vulnerability: { severity: 'critical' } });
    const run3 = filterAlertsToNotify([elevated], run2.nextFingerprints);
    assert.deepEqual(run3.toNotify.map((a) => a.number), [1]);
    assert.equal(run3.stateChanged, true);

    // Alert resolved -> pruned from state
    const run4 = filterAlertsToNotify([], run3.nextFingerprints);
    assert.deepEqual(run4.toNotify, []);
    assert.deepEqual(run4.nextFingerprints, []);
    assert.equal(run4.stateChanged, true);

    // Alert later reopened -> notified again
    const run5 = filterAlertsToNotify([elevated], run4.nextFingerprints);
    assert.deepEqual(run5.toNotify.map((a) => a.number), [1]);
    assert.equal(alertFingerprint(elevated).length, 64);
});

test('buildUrgentAlertsPayload returns null when empty and sorts critical before high', () => {
    assert.equal(buildUrgentAlertsPayload([], 'org/repo'), null);

    const high = makeAlert({ number: 1, security_vulnerability: { severity: 'high' } });
    const critical = makeAlert({
        number: 2,
        security_vulnerability: { severity: 'critical' },
        security_advisory: { cve_id: null, ghsa_id: 'GHSA-1111', summary: 'Critical flaw' },
    });

    const payload = buildUrgentAlertsPayload([high, critical], 'org/repo');
    assert.match(payload.message, /\*\[CRITICAL\]\*.*GHSA-1111/s);
    assert.ok(payload.message.indexOf('[CRITICAL]') < payload.message.indexOf('[HIGH]'));
    assert.match(payload.message, /&lt;summary&gt; &amp; details/);
});

test('buildWeeklyDigestPayload handles empty list, sorting, age, and security badge', () => {
    assert.equal(buildWeeklyDigestPayload([], 'org/repo'), null);

    const nowMs = Date.parse('2026-04-06T08:00:00Z');
    const prs = [
        {
            number: 20,
            title: 'Bump foo & bar',
            url: 'https://github.com/org/repo/pull/20',
            createdAt: '2026-04-05T08:00:00Z',
            labels: [{ name: 'dependencies' }],
        },
        {
            number: 15,
            title: 'Security bump <baz>',
            url: 'https://github.com/org/repo/pull/15',
            createdAt: '2026-04-01T08:00:00Z',
            labels: [{ name: 'security' }],
        },
    ];

    const payload = buildWeeklyDigestPayload(prs, 'org/repo', nowMs);
    assert.match(payload.message, /:rotating_light: <https:\/\/github\.com\/org\/repo\/pull\/15\|#15 Security bump &lt;baz&gt;> \(5d open\)/);
    assert.match(payload.message, /• <https:\/\/github\.com\/org\/repo\/pull\/20\|#20 Bump foo &amp; bar> \(1d open\)/);
    assert.ok(payload.message.indexOf('#15') < payload.message.indexOf('#20'));
});

test('postToSlack retries transient 5xx failures and fails fast on 400', async () => {
    let calls = 0;
    await postToSlack(
        'https://hooks.slack.com/triggers/test',
        { message: 'ok' },
        {
            retryDelayMs: 1,
            sleep: async () => {},
            fetchImpl: async () => {
                calls++;
                if (calls < 3) {
                    return new Response('temporary error', { status: 503 });
                }
                return new Response('ok', { status: 200 });
            },
        },
    );
    assert.equal(calls, 3);

    let badReqCalls = 0;
    await assert.rejects(
        () =>
            postToSlack(
                'https://hooks.slack.com/triggers/test',
                { message: 'bad' },
                {
                    retryDelayMs: 1,
                    sleep: async () => {},
                    fetchImpl: async () => {
                        badReqCalls++;
                        return new Response('bad request', { status: 400 });
                    },
                },
            ),
        /HTTP 400/,
    );
    assert.equal(badReqCalls, 1);
});