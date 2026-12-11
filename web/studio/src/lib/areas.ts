/**
 * What people come to Studio for, instead of what DevWeave stores. Each area answers one question, has a page of its own, and brings
 * the pages together that help with it.
 */
export type AreaId = 'today' | 'design' | 'monitor' | 'govern' | 'setup';

export interface AreaPageLink {
  to: string;
  label: string;
  /** What somebody does there, in one sentence. */
  says: string;
  /** Only Owners and Admins of the workspace can open it. */
  managers?: boolean;
  /** It draws the plan, so the area shows it first and as a picture. */
  picture?: 'knowledge' | 'work' | 'map';
}

export interface Area {
  id: AreaId;
  to: string;
  label: string;
  question: string;
  pages: AreaPageLink[];
}

export const AREAS: Area[] = [
  { id: 'today', to: '/today', label: 'Today', question: 'What needs me, and is it going as planned?', pages: [] },
  {
    id: 'design', to: '/design', label: 'Design', question: 'What are we building, and is the plan ready?',
    pages: [
      { to: '/plan-import', label: 'Plan review', says: 'Read a plan an agent proposed, and approve it or send it back.' },
      { to: '/knowledge', label: 'Knowledge', says: 'Goals, requirements and decisions, and lines between the ones that are connected.', picture: 'knowledge' },
      { to: '/work#board', label: 'Work plan', says: 'Milestones with their work, and lines to the work that waits for other work.', picture: 'work' },
      { to: '/plan-map', label: 'Plan map', says: 'Knowledge, its connections and the work that builds it, all on one map.', picture: 'map' },
      { to: '/plan-outline', label: 'Plan outline', says: 'Put the plan in order, and accept what agents add to it.' },
      { to: '/plan-versions', label: 'Plan versions', says: 'Lock the plan that agents build, and see what a change does to running work.' },
      { to: '/specifications', label: 'Specifications', says: 'Choices that hold for every agent, such as the database to use.' },
      { to: '/documents', label: 'Documents', says: 'Files the plan is based on.' },
    ],
  },
  {
    id: 'monitor', to: '/monitor', label: 'Monitor', question: 'Who is doing what, and where does it hold up?',
    pages: [
      { to: '/live', label: 'Live', says: 'Every agent on a timeline: what it did, what it does now, and until when.' },
      { to: '/work', label: 'Work', says: 'Every piece of work. Check what is finished, and approve it.' },
      { to: '/source-control', label: 'Source control', says: 'The way of each piece of work from a push to a merge on GitHub.' },
      { to: '/coordination', label: 'Campaigns', says: 'Start agents on a locked plan, and stop them.' },
      { to: '/activity', label: 'Activity', says: 'Who did what, and when.' },
    ],
  },
  {
    id: 'govern', to: '/govern', label: 'Govern', question: 'Who may do what, and are my rules kept?',
    pages: [
      { to: '/agents', label: 'Agents', says: 'Connect an agent, say what it may do, and stop it at once.', managers: true },
      { to: '/source-control#controls', label: 'Rules for agents', says: 'What you ask of agents when they use GitHub.' },
      { to: '/evidence', label: 'Evidence', says: 'Proof that the work does what it should.' },
      { to: '/reports', label: 'Reports', says: 'Numbers about the project, to read or to hand on.' },
    ],
  },
  {
    id: 'setup', to: '/setup', label: 'Setup', question: 'Is everything connected and in order?',
    pages: [
      { to: '/apps', label: 'Applications', says: 'Create an application, and choose the one you look at.' },
      { to: '/source-control#repositories', label: 'Repositories', says: 'Where the code is, and the connection with GitHub.' },
      { to: '/catalog', label: 'Catalog', says: 'The standards your specifications start from.' },
      { to: '/commercial', label: 'Usage', says: 'What this workspace used in the last 30 days.' },
      { to: '/settings', label: 'Settings', says: 'Who approves checked work, and the DevWeave assistant.' },
    ],
  },
];

export const areaById = (id: AreaId): Area => AREAS.find((area) => area.id === id)!;

/** The parts of Source control that people set up once, with the addresses it had before. */
const REPOSITORY_PARTS = ['#repositories', '#github', '#pins', '#setup'];

/** The address of the page as the menu knows it. One page can serve two areas. */
export function pageAddress(pathname: string, hash: string): string {
  const path = pathname.replace(/\/+$/, '') || '/';
  if (path === '/work' && hash === '#board') return '/work#board';
  if (path !== '/source-control') return path;
  return hash === '#controls' ? '/source-control#controls' : REPOSITORY_PARTS.includes(hash) ? '/source-control#repositories' : path;
}

/** The area a page belongs to. Null for an address the menu does not have. */
export function areaOf(pathname: string, hash: string): Area | null {
  const address = pageAddress(pathname, hash);
  return AREAS.find((area) => area.to === address || area.pages.some((page) => page.to === address)) ?? null;
}
