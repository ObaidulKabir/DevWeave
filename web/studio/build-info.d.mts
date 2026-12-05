export function buildInfo(): { version: string; commit: string; builtAt: string };
export function devweaveVersion(
  env?: Record<string, string | undefined>,
  readBase?: () => string | null,
  countCommits?: () => string | null,
): string;
export function proxyTarget(): string;
