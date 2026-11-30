import { useCallback, useState } from 'react';

export type Shell = 'bash' | 'powershell';

const STORAGE_KEY = 'devweave.studio.shell';

// PowerShell continues a line with a backtick and bash with a backslash. Both clash with JS string
// syntax, so they are named here instead of being escaped inline.
const BT = String.fromCharCode(96);
const BS = String.fromCharCode(92);
const NL = String.fromCharCode(10);

/** Ready-to-run command that exchanges a key secret for a short-lived bearer token. */
export function exchangeCommand(shell: Shell, exchangeUrl: string, secret: string): string {
  if (shell === 'powershell') {
    // ConvertTo-Json builds the body, so no quoting rules can break the request.
    return [
      `$token = (Invoke-RestMethod -Method Post -Uri "${exchangeUrl}" ${BT}`,
      `  -ContentType "application/json" ${BT}`,
      `  -Body (@{ secret = "${secret}" } | ConvertTo-Json)).accessToken`,
      '$token',
    ].join(NL);
  }
  return [
    `curl -s -X POST ${exchangeUrl} ${BS}`,
    `  -H "Content-Type: application/json" ${BS}`,
    `  -d '{"secret":"${secret}"}'`,
  ].join(NL);
}

/** Ready-to-run MCP initialize call. In PowerShell it continues from the $token set by the exchange. */
export function initializeCommand(shell: Shell, mcpUrl: string): string {
  if (shell === 'powershell') {
    return [
      `Invoke-RestMethod -Method Post -Uri "${mcpUrl}" ${BT}`,
      `  -Headers @{ Authorization = "Bearer $token" } ${BT}`,
      `  -ContentType "application/json" ${BT}`,
      `  -Body '{"jsonrpc":"2.0","id":1,"method":"initialize"}'`,
    ].join(NL);
  }
  return [
    `curl -s -X POST ${mcpUrl} ${BS}`,
    `  -H "Authorization: Bearer <accessToken from the exchange>" ${BS}`,
    `  -H "Content-Type: application/json" ${BS}`,
    `  -d '{"jsonrpc":"2.0","id":1,"method":"initialize"}'`,
  ].join(NL);
}

function initialShell(): Shell {
  try {
    const saved = window.localStorage.getItem(STORAGE_KEY);
    if (saved === 'bash' || saved === 'powershell') return saved;
  } catch {
    // Storage can be blocked; fall back to the platform default.
  }
  const platform = typeof navigator === 'undefined' ? '' : `${navigator.platform} ${navigator.userAgent}`;
  return /win/i.test(platform) ? 'powershell' : 'bash';
}

/** The shell the owner prefers for copy-paste commands, remembered per browser, defaulting to the platform's. */
export function useShell(): [Shell, (shell: Shell) => void] {
  const [shell, setShellState] = useState<Shell>(initialShell);
  const setShell = useCallback((next: Shell) => {
    setShellState(next);
    try {
      window.localStorage.setItem(STORAGE_KEY, next);
    } catch {
      // Not remembering the choice is fine.
    }
  }, []);
  return [shell, setShell];
}
