import { ReactNode, useCallback, useState } from 'react';
import { ApiError, describeFailure } from './api';

/**
 * Does something for the reader and, when it is refused, says why beside what they clicked. On a long page the message at the top
 * is out of sight, and then it looks as if nothing happened.
 */
export function useActHere() {
  const [busy, setBusy] = useState(false);
  const [refusal, setRefusal] = useState<{ at: string; why: string } | null>(null);

  /** Resolves to undefined when it was refused. `at` says where to show that. */
  const act = useCallback(async <T,>(at: string, action: () => Promise<T>): Promise<T | undefined> => {
    setBusy(true);
    setRefusal(null);
    try {
      return await action();
    } catch (error) {
      const why = !(error instanceof ApiError) ? 'DevWeave could not be reached. Try again.'
        : error.status === 401 ? 'Your sign-in has expired. Sign in again.'
          : error.status === 403 ? 'You may not do this.'
            : describeFailure(error);
      setRefusal({ at, why });
      return undefined;
    } finally {
      setBusy(false);
    }
  }, []);

  const refused = (at: string): ReactNode =>
    refusal?.at === at ? <p role="alert" className="mt-2 w-full break-words rounded-lg bg-rose-50 px-3 py-2 text-sm text-rose-800">{refusal.why}</p> : null;

  return { act, busy, refused };
}
