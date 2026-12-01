// Build identity baked into Studio at build time, so an owner can check which build they are looking at
// before re-testing something reported as fixed. Plain .mjs because the Studio project has no Node typings.
import { execSync } from 'node:child_process';
import { readFileSync } from 'node:fs';

function gitCommit() {
  // Docker builds exclude .git, so the commit is passed in as VITE_BUILD_COMMIT there.
  const fromEnv = process.env.VITE_BUILD_COMMIT;
  if (fromEnv && fromEnv !== 'unknown') return fromEnv;
  try {
    return execSync('git rev-parse --short HEAD', { stdio: ['ignore', 'pipe', 'ignore'] }).toString().trim();
  } catch {
    return 'unknown';
  }
}

export function buildInfo() {
  const pkg = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf-8'));
  return { version: String(pkg.version), commit: gitCommit(), builtAt: new Date().toISOString() };
}

/**
 * Where the dev server forwards API calls. Defaults to the usual local API; set VITE_PROXY_TARGET to point a dev
 * server at another one, for example a second API on a scratch database, without editing the config.
 */
export function proxyTarget() {
  return process.env.VITE_PROXY_TARGET || 'http://localhost:5080';
}
