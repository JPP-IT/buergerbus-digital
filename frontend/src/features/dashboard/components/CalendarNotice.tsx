import type { Ref } from "react";

type CalendarNoticeProps = {
  message: string;
  onClose: () => void;
  ref?: Ref<HTMLDivElement>;
};

export function CalendarNotice({ message, onClose, ref }: CalendarNoticeProps) {
  return (
    <div
      ref={ref}
      role="status"
      className="mt-4 flex items-start justify-between gap-3 rounded-2xl border border-amber-300 bg-amber-50 px-4 py-3 text-sm font-medium text-amber-950"
    >
      <p className="min-w-0 break-words">{message}</p>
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
