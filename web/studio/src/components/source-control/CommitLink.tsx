/** A commit by its first seven characters. It is a link only when there is an address that can be trusted. */
export function CommitLink({ sha, href }: { sha: string; href?: string | null }) {
  const short = sha.slice(0, 7);
  return href ? (
    <a className="font-mono font-semibold text-[var(--signal)] hover:underline" href={href} target="_blank" rel="noreferrer">{short}</a>
  ) : <span className="font-mono">{short}</span>;
}

/** The pull request an agent named when it reported a commit. */
export function PullRequestLink({ href }: { href: string }) {
  return <a className="font-semibold text-[var(--signal)] hover:underline" href={href} target="_blank" rel="noreferrer">pull request #{href.split('/').at(-1)}</a>;
}
