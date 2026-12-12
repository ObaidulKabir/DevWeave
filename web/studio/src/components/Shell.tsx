import { useEffect, useState } from 'react';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { areaOf, AREAS, pageAddress } from '../lib/areas';
import { usePlatformAccess } from '../lib/platform';
import { useWaiting } from '../lib/waiting';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { BrandMark } from './BrandMark';
import { BuildInfo } from './BuildInfo';

export function Shell() {
  const navigate = useNavigate();
  const { logout, principalId, source } = useAuth();
  const { tenantId, project, projects, setProjectId, connection, live, error, workspaceRole, managesWorkspace } = useWorkspace();
  const { pathname, hash } = useLocation();
  const runsPlatform = usePlatformAccess();
  const { groups, total } = useWaiting();
  const here = pageAddress(pathname, hash);
  const area = areaOf(pathname, hash);
  /** Only who can decide is told how much waits. */
  const decides = project?.mayManage !== false;
  const waitingIn = (id: string) => (!decides ? 0 : id === 'today' ? total : groups.filter((group) => group.area === id).reduce((sum, group) => sum + group.count, 0));
  /** On a phone the menu lies over the page, and only while it is open. */
  const [menuOpen, setMenuOpen] = useState(false);

  useEffect(() => setMenuOpen(false), [pathname, hash]);

  useEffect(() => {
    if (!menuOpen) return;
    const close = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setMenuOpen(false);
    };
    window.addEventListener('keydown', close);
    return () => window.removeEventListener('keydown', close);
  }, [menuOpen]);

  function onLogout() {
    logout();
    navigate('/', { replace: true });
  }

  return (
    <div className="studio-shell flex min-h-screen">
      {menuOpen ? (
        <button type="button" className="fixed inset-0 z-30 bg-[rgba(11,19,32,0.45)] md:hidden" aria-label="Close menu" onClick={() => setMenuOpen(false)} />
      ) : null}
      <aside
        id="studio-menu"
        className={`studio-nav-rail ${menuOpen ? 'is-open flex' : 'hidden'} w-72 max-w-[85vw] shrink-0 flex-col border-r border-[var(--line)] bg-white md:flex md:w-56 md:bg-white/95 lg:w-64`}
        aria-label="Studio navigation"
      >
        <div className="border-b border-[var(--line)] px-4 py-4">
          <BrandMark
            variant="icon"
            to="/today"
            imgClassName="h-12 w-12 rounded-xl object-contain bg-white ring-1 ring-[var(--line)]"
          />
          <p className="mt-3 font-display text-lg font-extrabold tracking-tight text-[var(--ink)]">DevWeave</p>
          <p className="mt-0.5 text-[10px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">
            Owner Studio
          </p>
        </div>

        <nav className="flex-1 space-y-1 overflow-y-auto px-2 py-3" aria-label="Primary">
          {AREAS.map((entry) => {
            const open = entry.id === area?.id;
            const waits = waitingIn(entry.id);
            return (
              <div key={entry.id}>
                <Link
                  to={entry.to}
                  aria-current={here === entry.to ? 'page' : undefined}
                  className={`flex items-center justify-between gap-2 rounded-lg px-3 py-2.5 text-base font-semibold transition ${open ? 'bg-teal-50 text-[var(--signal)]' : 'text-[var(--ink-soft)] hover:bg-[var(--mist)] hover:text-[var(--ink)]'}`}
                >
                  <span>{entry.label}</span>
                  {waits > 0 ? <span className="rounded-full bg-amber-700 px-2 py-0.5 text-[11px] font-bold leading-none text-white">{waits}<span className="sr-only"> waiting for you</span></span> : null}
                </Link>
                {/* Only the pages of the area somebody is in, so that the menu stays short. */}
                {open && entry.pages.length > 0 ? (
                  <ul className="mb-2 ml-3 mt-1 space-y-0.5 border-l border-[var(--line)] pl-2">
                    {entry.pages.filter((page) => !page.managers || managesWorkspace).map((page) => (
                      <li key={page.to}>
                        <Link
                          to={page.to}
                          aria-current={here === page.to ? 'page' : undefined}
                          className={`block rounded-lg px-3 py-1.5 text-sm transition ${here === page.to ? 'bg-teal-50 font-semibold text-[var(--signal)]' : 'text-[var(--ink-soft)] hover:bg-[var(--mist)] hover:text-[var(--ink)]'}`}
                        >
                          {page.label}
                        </Link>
                      </li>
                    ))}
                  </ul>
                ) : null}
              </div>
            );
          })}
          {/* Apart from the areas of the tenant: it is about every tenant, and only the platform's people see it. */}
          {runsPlatform ? (
            <Link
              to="/platform"
              aria-current={pathname === '/platform' ? 'page' : undefined}
              className={`mt-3 block rounded-lg border-t border-[var(--line)] px-3 py-2.5 text-base font-semibold transition ${pathname === '/platform' ? 'bg-teal-50 text-[var(--signal)]' : 'text-[var(--ink-soft)] hover:bg-[var(--mist)] hover:text-[var(--ink)]'}`}
            >
              Platform
            </Link>
          ) : null}
        </nav>

        <div className="mt-auto space-y-2 border-t border-[var(--line)] px-3 py-3">
          <div className="rounded-xl border border-[var(--line)] bg-[var(--mist)]/60 p-3 text-xs text-[var(--muted)]">
            <p className="font-semibold text-[var(--ink-soft)]">Control plane</p>
            <p className="mt-2 flex items-center gap-2">
              <span
                className={`h-2 w-2 rounded-full ${
                  connection === 'online' ? 'bg-emerald-400' : connection === 'checking' ? 'bg-amber-300' : 'bg-rose-400'
                }`}
                aria-hidden="true"
              />
              <span>{connection}</span>
            </p>
            {principalId ? (
              <p className="mt-2 font-mono text-[10px]">
                {workspaceRole ?? 'Signed in as'} {principalId.slice(0, 8)}…
                {source === 'env' ? ' · env' : ''}
              </p>
            ) : null}
          </div>
          <BuildInfo />
          <button
            type="button"
            className="w-full rounded-xl border border-[var(--line)] bg-white px-3 py-2 text-left text-sm font-semibold text-[var(--ink-soft)] transition hover:bg-[var(--mist)]"
            onClick={onLogout}
          >
            Sign out
          </button>
        </div>
      </aside>

      <div className="min-w-0 flex-1">
        <header className="border-b border-[var(--line)] bg-white/80 px-4 py-4 backdrop-blur sm:px-8">
          <div className="flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
            <div className="flex min-w-0 items-center gap-3 sm:gap-4">
              {/* A button has a display of its own, which would win over hiding it here. */}
              <div className="shrink-0 md:hidden">
                <button type="button" className="btn btn-ghost" aria-expanded={menuOpen} aria-controls="studio-menu" onClick={() => setMenuOpen(true)}>Menu</button>
              </div>
              <BrandMark
                variant="icon"
                to="/today"
                className="hidden shrink-0 md:block"
                imgClassName="h-16 w-16 rounded-xl object-contain bg-white ring-1 ring-[var(--line)] sm:h-[72px] sm:w-[72px]"
              />
              <div className="min-w-0">
                <Link
                  to="/today"
                  className="hidden font-display text-3xl md:block font-extrabold leading-none tracking-tight text-[var(--ink)] hover:opacity-90 sm:text-[2.35rem]"
                >
                  DevWeave
                </Link>
                <h1 className="truncate text-base font-medium md:mt-2 leading-snug tracking-tight text-[var(--ink-soft)] sm:text-lg">
                  {project?.name ?? (connection === 'checking' ? 'Loading your applications…' : 'No application yet')}
                  {project?.key ? (
                    <span className="ml-2 font-mono text-xs font-normal text-[var(--muted)]">{project.key}</span>
                  ) : null}
                </h1>
                <p className="mt-0.5 hidden text-[11px] text-[var(--muted)] md:block">
                  Tenant <span className="font-mono">{tenantId ?? 'preview'}</span>
                  {' · '}
                  Project <span className="font-mono">{project?.id.slice(0, 8) ?? '—'}</span>
                </p>
              </div>
            </div>
            <div className="flex flex-wrap items-center gap-3">
              <label className="text-xs text-[var(--muted)]" htmlFor="project-switcher">
                Project
              </label>
              <select
                id="project-switcher"
                className="field max-w-xs"
                value={project?.id ?? ''}
                onChange={(event) => setProjectId(event.target.value)}
              >
                {projects.length === 0 ? <option value="">{connection === 'checking' ? 'Loading…' : 'No applications yet'}</option> : null}
                {projects.map((item) => (
                  <option key={item.id} value={item.id}>{item.name}</option>
                ))}
              </select>
              <span className={`rounded-full px-3 py-1.5 text-xs font-semibold ${live && connection !== 'checking' ? 'bg-emerald-50 text-emerald-800' : 'bg-amber-50 text-amber-900'}`}>
                {connection === 'checking' ? 'Connecting…' : live ? 'Live API' : 'Preview mode'}
              </span>
            </div>
          </div>
        </header>

        <div className="mx-auto max-w-7xl px-4 py-5 sm:px-8 md:py-8">
          {error ? (
            <div role="alert" className="mb-5 rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-800">
              {error}
            </div>
          ) : null}
          <Outlet />
        </div>
      </div>
    </div>
  );
}
