import { exchangeCommand, initializeCommand, useShell, type Shell } from '../lib/connectCommands';

const SHELLS: Array<[Shell, string]> = [
  ['bash', 'bash / curl'],
  ['powershell', 'PowerShell'],
];

/**
 * Copy-ready commands for a freshly issued key: exchange the secret for a bearer token and, when an MCP
 * URL is given, call MCP initialize. The owner picks bash or PowerShell; the choice is remembered.
 */
export function ConnectCommands({
  exchangeUrl,
  secret,
  mcpUrl,
  onNote,
}: {
  exchangeUrl: string;
  secret: string;
  mcpUrl?: string;
  onNote: (message: string) => void;
}) {
  const [shell, setShell] = useShell();
  const exchange = exchangeCommand(shell, exchangeUrl, secret);

  async function copy(text: string, what: string) {
    try {
      await navigator.clipboard.writeText(text);
      onNote(`${what} copied.`);
    } catch {
      onNote('Clipboard blocked: select the command and copy it manually.');
    }
  }

  return (
    <div className="mt-3">
      <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Command shell">
        <span className="text-xs font-semibold uppercase tracking-[0.12em] text-amber-900">Commands for</span>
        {SHELLS.map(([value, label]) => (
          <button
            key={value}
            type="button"
            aria-pressed={shell === value}
            className={`rounded-lg border px-2 py-1 text-xs font-semibold ${
              shell === value ? 'border-amber-700 bg-amber-100 text-amber-950' : 'border-amber-200 bg-white text-amber-900'
            }`}
            onClick={() => setShell(value)}
          >
            {label}
          </button>
        ))}
      </div>

      <p className="mt-3 text-xs font-semibold uppercase tracking-[0.12em] text-amber-900">
        1 · Exchange the key for a bearer token
      </p>
      <pre className="mt-1 overflow-x-auto rounded-lg border border-amber-200 bg-white px-3 py-2 font-mono text-[11px] text-[var(--ink)]">
        {exchange}
      </pre>

      {mcpUrl ? (
        <>
          <p className="mt-3 text-xs font-semibold uppercase tracking-[0.12em] text-amber-900">2 · Call MCP initialize</p>
          <pre className="mt-1 overflow-x-auto rounded-lg border border-amber-200 bg-white px-3 py-2 font-mono text-[11px] text-[var(--ink)]">
            {initializeCommand(shell, mcpUrl)}
          </pre>
        </>
      ) : null}

      <div className="mt-3 flex flex-wrap gap-2">
        <button type="button" className="btn btn-ghost" onClick={() => void copy(exchange, 'Exchange command')}>
          Copy exchange command
        </button>
        {mcpUrl ? (
          <button
            type="button"
            className="btn btn-ghost"
            onClick={() => void copy(initializeCommand(shell, mcpUrl), 'Initialize command')}
          >
            Copy initialize command
          </button>
        ) : null}
      </div>
    </div>
  );
}
