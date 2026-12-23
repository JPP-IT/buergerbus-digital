import { useEffect, useState } from "react";

// A fast answer needs no notice, it would only flicker while somebody pages through the months.
const DELAY_MS = 300;

/** Days whose rides are still on their way are empty and would look as if nothing were planned. */
export function CalendarLoadingNotice({ isLoading }: { isLoading: boolean }) {
  const [isSlow, setIsSlow] = useState(false);

  useEffect(() => {
    if (!isLoading) {
      return;
    }

    const timer = window.setTimeout(() => setIsSlow(true), DELAY_MS);
    return () => {
      window.clearTimeout(timer);
      setIsSlow(false);
    };
  }, [isLoading]);

  return (
    <div role="status" className="pointer-events-none absolute inset-x-0 top-10 z-20 flex justify-center">
      {isSlow ? (
        <span className="rounded-full bg-[#0053a0] px-4 py-2 text-sm font-semibold text-white shadow-lg">
          Kalender wird geladen …
        </span>
      ) : null}
    </div>
  );
}
