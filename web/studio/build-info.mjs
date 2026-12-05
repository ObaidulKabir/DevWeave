// Build identity baked into Studio at build time, so an owner can check which build they are looking at
// before re-testing something reported as fixed. Plain .mjs because the Studio project has no Node typings.
import { execSync } from 'node:child_process';
import { readFileSync } from 'node:fs';

function git(command) {
  try {
    return execSync(`git ${command}`, { stdio: ['ignore', 'pipe', 'ignore'] }).toString().trim();
  } catch {
    return null;
  }
}

function gitCommit() {
  // Docker builds exclude .git, so the commit is passed in as VITE_BUILD_COMMIT there.
  const fromEnv = process.env.VITE_BUILD_COMMIT;
  if (fromEnv && fromEnv !== 'unknown') return fromEnv;
  return git('rev-parse --short HEAD') ?? 'unknown';
}

/**
 * The DevWeave version, MAJOR.MINOR.BUILD (docs/version-policy.md): MAJOR.MINOR from the repo's VERSION file and
 * BUILD the number of commits on main's first-parent line, the same number the API and MCP report. Docker builds
 * have neither the file nor .git in their context, so the deploy passes the whole version as VITE_DEVWEAVE_VERSION.
 */
export function devweaveVersion(env = process.env, readBase = readVersionFile, countCommits = commitCount) {
  if (env.VITE_DEVWEAVE_VERSION) return env.VITE_DEVWEAVE_VERSION;
  const base = readBase();
  const count = countCommits();
  if (base && count) return `${base}.${count}`;
  return `${base ?? '0.0'}.0-dev`;
}

function readVersionFile() {
  try {
    return readFileSync(new URL('../../VERSION', import.meta.url), 'utf-8').trim() || null;
  } catch {
    return null;
  }
}

function commitCount() {
  const count = git('rev-list --count --first-parent HEAD');
  return count && /^\d+$/.test(count) ? count : null;
}

export function buildInfo() {
  return { version: devweaveVersion(), commit: gitCommit(), builtAt: new Date().toISOString() };
}

/**
 * Where the dev server forwards API calls. Defaults to the usual local API; set VITE_PROXY_TARGET to point a dev
 * server at another one, for example a second API on a scratch database, without editing the config.
 */
export function proxyTarget() {
  return process.env.VITE_PROXY_TARGET || 'http://localhost:5080';
}
