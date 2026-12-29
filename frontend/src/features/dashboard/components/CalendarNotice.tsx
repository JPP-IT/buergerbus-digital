import type { Ref } from "react";

// What was refused after its window was closed: something about a ride, the tick of a passenger or the form of a new ride.
export type RefusedAction = `${"drive" | "file" | "form" | "check" | "new"} ${number}`;

type CalendarNoticeProps = {
  message: string;
  onClose: () => void;
  ref?: Ref<HTMLDivElement>;
};

// Stands in a region with the role "status" that is on the page before: screen readers only tell what changes in it.
// With large letters "OK" goes below the text. Beside it only a few letters would fit in a line.
export function CalendarNotice({ message, onClose, ref }: CalendarNoticeProps) {
  return (
    <div
      ref={ref}
      className="mt-4 flex flex-wrap items-start justify-end gap-x-3 gap-y-2 rounded-2xl border border-amber-300 bg-amber-50 px-4 py-3 text-sm font-medium text-amber-950"
    >
      <p className="min-w-0 flex-[1_1_10rem] break-words">{message}</p>
      <button
        type="button"
        onClick={onClose}
        className="-my-2 -mr-2 inline-flex min-h-11 min-w-11 shrink-0 items-center justify-center rounded-xl font-semibold text-amber-900 transition hover:bg-amber-100"
        aria-label="Hinweis schließen"
      >
        OK
      </button>
    </div>
  );
}
