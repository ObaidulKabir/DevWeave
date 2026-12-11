import type { PlanStatusCampaign, WorkEffect } from './types';

/**
 * Campaigns that are still live (active or proposed) on a plan version that is no longer current.
 * Suspended and completed ones are already handled, so they are not counted. Every screen that talks about
 * "campaigns still on an older version" must use this one definition so the numbers always agree.
 */
export function campaignsStillOnOlderPlan(campaigns: PlanStatusCampaign[] | null | undefined): PlanStatusCampaign[] {
  return (campaigns ?? []).filter((c) => !c.onCurrentPlan && (c.status === 'Active' || c.status === 'Proposed'));
}

/** A plan version as people read it: 1.2. Servers from before minor versions only send how many times the plan was locked. */
export function versionName(version: string | null | undefined, planVersion: number | null | undefined): string {
  return version || (planVersion ? `${planVersion}.0` : '?');
}

/** What can happen to running work, in the order people care about it. */
export const WORK_EFFECTS: { effect: WorkEffect['effect']; title: string; tone: 'ok' | 'info' | 'warn' }[] = [
  { effect: 'Stops', title: 'Stops until you decide', tone: 'warn' },
  { effect: 'ReadsAgain', title: 'Pauses until its agent has read the new text', tone: 'info' },
  { effect: 'GoesOnAndChecks', title: 'Goes on, and its agent checks that it still fits', tone: 'ok' },
  { effect: 'GoesOn', title: 'Goes on as it is', tone: 'ok' },
];
