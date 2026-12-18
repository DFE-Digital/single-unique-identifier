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

const TEST_HMAC_KEY = 'test-hmac-secret-key';

const makeAlert = (overrides = {}) => ({
    number: 10,
    state: 'open',
    created_at: '2026-04-01T10:00:00Z',
    updated_at: '2026-04-01T10:00:00Z',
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

test('alertFingerprint requires HMAC key and changes with key or updated_at', () => {
    const alert = makeAlert();
    assert.throws(() => alertFingerprint(alert, ''), /DEPENDABOT_ALERT_STATE_HMAC_KEY/);

    const fpA = alertFingerprint(alert, 'key-a');
    const fpB = alertFingerprint(alert, 'key-b');
    const fpUpdated = alertFingerprint(makeAlert({ updated_at: '2026-04-02T12:00:00Z' }), 'key-a');

    assert.equal(fpA.length, 64);
    assert.notEqual(fpA, fpB);
    assert.notEqual(fpA, fpUpdated);
});

test('filterAlertsToNotify handles severity filtering, deduplication, reopen, update, and elevation', () => {
    const highAlert = makeAlert({ number: 1, security_vulnerability: { severity: 'high' } });
    const mediumAlert = makeAlert({ number: 2, security_vulnerability: { severity: 'medium' } });
    const closedAlert = makeAlert({ number: 3, state: 'fixed', security_vulnerability: { severity: 'critical' } });

    // First run: only open high/critical alerts notified
    const run1 = filterAlertsToNotify([highAlert, mediumAlert, closedAlert], [], TEST_HMAC_KEY);
    assert.deepEqual(run1.toNotify.map((a) => a.number), [1]);
    assert.equal(run1.stateChanged, true);

    // Second run: already notified -> skipped
    const run2 = filterAlertsToNotify([highAlert], run1.nextFingerprints, TEST_HMAC_KEY);
    assert.deepEqual(run2.toNotify, []);
    assert.equal(run2.stateChanged, false);

    // Resolved and reopened between polling runs -> updated_at changes -> notified again
    const reopenedBetweenRuns = makeAlert({
        number: 1,
        security_vulnerability: { severity: 'high' },
        updated_at: '2026-04-01T10:30:00Z',
    });
    const run3 = filterAlertsToNotify([reopenedBetweenRuns], run2.nextFingerprints, TEST_HMAC_KEY);
    assert.deepEqual(run3.toNotify.map((a) => a.number), [1]);
    assert.equal(run3.stateChanged, true);

    // Severity elevated from high -> critical -> notified again
    const elevated = makeAlert({
        number: 1,
        security_vulnerability: { severity: 'critical' },
        updated_at: '2026-04-01T11:00:00Z',
    });
    const run4 = filterAlertsToNotify([elevated], run3.nextFingerprints, TEST_HMAC_KEY);
    assert.deepEqual(run4.toNotify.map((a) => a.number), [1]);
    assert.equal(run4.stateChanged, true);

    // Alert resolved -> pruned from state
    const run5 = filterAlertsToNotify([], run4.nextFingerprints, TEST_HMAC_KEY);
    assert.deepEqual(run5.toNotify, []);
    assert.deepEqual(run5.nextFingerprints, []);
    assert.equal(run5.stateChanged, true);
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
    assert.match(payload.message, /• \[CRITICAL\].*GHSA-1111: Critical flaw/);
    assert.ok(payload.message.indexOf('[CRITICAL]') < payload.message.indexOf('[HIGH]'));
    assert.match(payload.message, /2 new or updated Critical\/High Dependabot alerts/);
    assert.match(payload.message, /Synthetic vulnerability <summary> & details/);
    assert.doesNotMatch(payload.message, /<https?:\/\/[^|]+\|/);
});

test('buildWeeklyDigestPayload handles empty list, sorting, age, singular/plural, and security badge', () => {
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
    assert.match(payload.message, /has 2 open Dependabot PRs ahead of refinement:/);
    assert.match(payload.message, /🚨 #15 Security bump <baz> \(5d open\)\nhttps:\/\/github\.com\/org\/repo\/pull\/15/);
    assert.match(payload.message, /• #20 Bump foo & bar \(1d open\)\nhttps:\/\/github\.com\/org\/repo\/pull\/20/);
    assert.ok(payload.message.indexOf('#15') < payload.message.indexOf('#20'));
    assert.doesNotMatch(payload.message, /<https?:\/\/[^|]+\|/);

    const single = buildWeeklyDigestPayload([prs[0]], 'org/repo', nowMs);
    assert.match(single.message, /has 1 open Dependabot PR ahead of refinement:/);
});

test('postToSlack retries transient 5xx failures, fails fast on 400, and omits response body', async () => {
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
                        return new Response('sensitive-slack-body-details', { status: 400 });
                    },
                },
            ),
        (err) => {
            assert.equal(err.message, 'Slack webhook failed with HTTP 400');
            assert.doesNotMatch(err.message, /sensitive-slack-body-details/);
            return true;
        },
    );
    assert.equal(badReqCalls, 1);
});