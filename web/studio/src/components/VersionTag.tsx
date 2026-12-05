/** The commit baked into this Studio build, shortened, or null when the build did not record one. */
export function studioCommit(): string | null {
  return !__DEVWEAVE_COMMIT__ || __DEVWEAVE_COMMIT__ === 'unknown' ? null : __DEVWEAVE_COMMIT__.slice(0, 7);
}

/**
 * Which DevWeave build this page comes from, readable without signing in: the version (MAJOR.MINOR.BUILD, see
 * docs/version-policy.md), which rises with every merge to main, and the commit.
 */
export function VersionTag({ className = '' }: { className?: string }) {
  const commit = studioCommit();
  return (
    <p className={`font-mono text-xs text-[var(--muted)] ${className}`} title={`Built ${__DEVWEAVE_BUILT_AT__}`}>
      DevWeave {__DEVWEAVE_VERSION__}
      {commit ? ` · ${commit}` : ''}
    </p>
  );
}
