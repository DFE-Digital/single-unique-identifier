import { createHmac } from 'node:crypto';
import { appendFile, readFile, writeFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';

const URGENT_SEVERITIES = new Set(['critical', 'high']);

export function escapeSlackMrkdwn(text) {
    return String(text ?? '')
        .replaceAll('&', '&amp;')
        .replaceAll('<', '&lt;')
        .replaceAll('>', '&gt;');
}

export function flattenPaginatedPages(parsed) {
    if (!Array.isArray(parsed)) {
        return [];
    }
    return parsed.flatMap((entry) => (Array.isArray(entry) ? entry : [entry]));
}

export function alertFingerprint(alert, hmacKey) {
    if (!hmacKey) {
        throw new Error('DEPENDABOT_ALERT_STATE_HMAC_KEY secret is not configured.');
    }
    const severity = String(alert?.security_vulnerability?.severity ?? '').toLowerCase();
    const updatedAt = String(alert?.updated_at ?? '');
    return createHmac('sha256', hmacKey)
        .update(`${alert.number}:${severity}:${updatedAt}`)
        .digest('hex');
}

export function filterAlertsToNotify(alerts, previousFingerprints = [], hmacKey) {
    if (!hmacKey) {
        throw new Error('DEPENDABOT_ALERT_STATE_HMAC_KEY secret is not configured.');
    }

    const previousSet = new Set(previousFingerprints);
    const urgentOpen = alerts.filter((alert) => {
        const severity = String(alert?.security_vulnerability?.severity ?? '').toLowerCase();
        const isOpen = alert?.state == null || alert.state === 'open';
        return isOpen && URGENT_SEVERITIES.has(severity);
    });

    const nextSet = new Set();
    const toNotify = [];

    for (const alert of urgentOpen) {
        const fp = alertFingerprint(alert, hmacKey);
        nextSet.add(fp);
        if (!previousSet.has(fp)) {
            toNotify.push(alert);
        }
    }

    const nextFingerprints = [...nextSet].sort();
    const prevSorted = [...previousSet].sort();
    const stateChanged =
        nextFingerprints.length !== prevSorted.length ||
        nextFingerprints.some((fp, idx) => fp !== prevSorted[idx]);

    return { toNotify, nextFingerprints, stateChanged };
}

export function buildWeeklyDigestPayload(prs, repo, nowMs = Date.now()) {
    if (!Array.isArray(prs) || prs.length === 0) {
        return null;
    }

    const lines = [...prs]
        .sort((a, b) => Date.parse(a.createdAt) - Date.parse(b.createdAt))
        .map((pr) => {
            const ageDays = Math.max(0, Math.floor((nowMs - Date.parse(pr.createdAt)) / 86_400_000));
            const isSecurity = Array.isArray(pr.labels) && pr.labels.some((l) => /security/i.test(l.name ?? ''));
            const prefix = isSecurity ? '🚨' : '•';
            return `${prefix} #${pr.number} ${pr.title} (${ageDays}d open)\n${pr.url}`;
        });

    const prWord = lines.length === 1 ? 'PR' : 'PRs';

    return {
        message:
            `📦 Weekly Dependabot PR Reminder\n` +
            `${repo} has ${lines.length} open Dependabot ${prWord} ahead of refinement:\n\n` +
            `${lines.join('\n\n')}\n\n` +
            `View all open Dependabot PRs:\nhttps://github.com/${repo}/pulls?q=is%3Apr+is%3Aopen+author%3Aapp%2Fdependabot`,
    };
}

export function buildUrgentAlertsPayload(alerts, repo) {
    if (!Array.isArray(alerts) || alerts.length === 0) {
        return null;
    }

    const rank = (a) => (String(a?.security_vulnerability?.severity).toLowerCase() === 'critical' ? 0 : 1);
    const lines = [...alerts]
        .sort((a, b) => rank(a) - rank(b) || Date.parse(a.created_at) - Date.parse(b.created_at))
        .map((alert) => {
            const severity = String(alert.security_vulnerability.severity).toUpperCase();
            const pkg = alert.dependency?.package?.name ?? 'unknown';
            const manifest = alert.dependency?.manifest_path ?? 'unknown';
            const id = alert.security_advisory?.cve_id || alert.security_advisory?.ghsa_id || 'alert';
            const summary = alert.security_advisory?.summary ?? '';
            return `• [${severity}] ${pkg} (${manifest}) — ${id}: ${summary}\n${alert.html_url}`;
        });

    const alertWord = lines.length === 1 ? 'alert' : 'alerts';

    return {
        message:
            `🚨 Urgent: Critical/High Security Vulnerability\n` +
            `${lines.length} new or updated Critical/High Dependabot ${alertWord} detected in ${repo}:\n\n` +
            `${lines.join('\n\n')}\n\n` +
            `Review Dependabot security alerts:\nhttps://github.com/${repo}/security/dependabot?q=is%3Aopen+severity%3Acritical%2Chigh`,
    };
}

export async function postToSlack(
    webhookUrl,
    payload,
    {
        timeoutMs = 15_000,
        maxAttempts = 3,
        retryDelayMs = 1_000,
        fetchImpl = fetch,
        sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
    } = {},
) {
    if (!webhookUrl) {
        throw new Error('SLACK_DEPENDENCY_WEBHOOK_URL secret is not configured.');
    }

    let lastError;
    for (let attempt = 1; attempt <= maxAttempts; attempt++) {
        try {
            const response = await fetchImpl(webhookUrl, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(payload),
                signal: AbortSignal.timeout(timeoutMs),
            });

            if (response.ok) {
                return;
            }

            const retryable = response.status === 429 || response.status >= 500;
            lastError = new Error(`Slack webhook failed with HTTP ${response.status}`);

            if (!retryable || attempt === maxAttempts) {
                throw lastError;
            }
        } catch (err) {
            lastError = err;
            if (attempt === maxAttempts || /HTTP 4(?!29)\d\d/.test(err.message)) {
                throw lastError;
            }
        }

        await sleep(retryDelayMs * 2 ** (attempt - 1));
    }

    throw lastError;
}

async function readStdin() {
    const chunks = [];
    for await (const chunk of process.stdin) {
        chunks.push(chunk);
    }
    return Buffer.concat(chunks).toString('utf8');
}

async function loadState(stateFile) {
    try {
        const raw = await readFile(stateFile, 'utf8');
        const parsed = JSON.parse(raw);
        return Array.isArray(parsed?.notified) ? parsed.notified : [];
    } catch (err) {
        if (err.code === 'ENOENT') {
            return [];
        }
        throw err;
    }
}

async function setGithubOutput(key, value) {
    if (process.env.GITHUB_OUTPUT) {
        await appendFile(process.env.GITHUB_OUTPUT, `${key}=${value}\n`);
    }
}

async function main() {
    const mode = process.argv[2];
    const repo = process.env.GITHUB_REPOSITORY ?? '';
    const webhookUrl = process.env.SLACK_WEBHOOK_URL ?? '';
    const dryRun = process.env.DRY_RUN === 'true';
    const input = await readStdin();

    if (mode === 'weekly-digest') {
        const prs = JSON.parse(input || '[]');
        const payload = buildWeeklyDigestPayload(prs, repo);
        if (!payload) {
            console.log('No open Dependabot PRs. Skipping Slack notification.');
            return;
        }

        if (dryRun) {
            console.log(JSON.stringify(payload, null, 2));
            return;
        }

        await postToSlack(webhookUrl, payload);
        console.log(`Posted weekly digest for ${prs.length} open Dependabot PR(s).`);
        return;
    }

    if (mode === 'urgent-alerts') {
        const stateFile = process.env.STATE_FILE || '.dependabot-notified-alerts.json';
        const hmacKey = process.env.ALERT_STATE_HMAC_KEY ?? '';
        const pages = JSON.parse(input || '[]');
        const alerts = flattenPaginatedPages(pages);
        const previousFingerprints = await loadState(stateFile);
        const { toNotify, nextFingerprints, stateChanged } = filterAlertsToNotify(
            alerts,
            previousFingerprints,
            hmacKey,
        );

        if (toNotify.length === 0) {
            console.log('No new or updated Critical/High Dependabot alerts.');
            if (stateChanged && !dryRun) {
                await writeFile(stateFile, JSON.stringify({ notified: nextFingerprints }, null, 2));
            }
            await setGithubOutput('state_changed', String(stateChanged && !dryRun));
            return;
        }

        const payload = buildUrgentAlertsPayload(toNotify, repo);

        if (dryRun) {
            // Never print alert details or Slack payloads in public Actions logs.
            console.log(
                `Dry run: ${toNotify.length} Critical/High alert(s) would be notified (payload omitted to avoid exposing security details in public logs).`,
            );
            await setGithubOutput('state_changed', 'false');
            return;
        }

        await postToSlack(webhookUrl, payload);
        await writeFile(stateFile, JSON.stringify({ notified: nextFingerprints }, null, 2));
        await setGithubOutput('state_changed', 'true');
        console.log(`Posted urgent alert notification for ${toNotify.length} Critical/High alert(s).`);
        return;
    }

    throw new Error(`Unknown mode "${mode}". Expected "weekly-digest" or "urgent-alerts".`);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    main().catch((err) => {
        console.error(`::error::${err.message}`);
        process.exit(1);
    });
}