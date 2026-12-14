// The one modal dialog of the dashboard (WCAG 2.2: focus moves in and stays in, Esc closes,
// focus returns to the control that opened it, the title names the dialog).

import { useEffect, useId, useRef, type ReactNode } from "react";
import { Icon } from "./Icon";
import css from "./Dialog.module.css";

interface DialogProps {
  title: ReactNode;
  onClose: () => void;
  children: ReactNode;
  width?: number | string;
  // A panel along the right edge instead of a centred box.
  drawer?: boolean;
  // Extra content in the header, before the close button.
  actions?: ReactNode;
}

export function Dialog({ title, onClose, children, width = 460, drawer = false, actions }: DialogProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const close = useRef(onClose);
  useEffect(() => {
    close.current = onClose;
  }, [onClose]);

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;
    const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    dialog.showModal();
    // The field marked data-autofocus gets the focus; otherwise the browser picks the first control.
    dialog.querySelector<HTMLElement>("[data-autofocus]")?.focus();

    const onCancel = (e: Event) => {
      e.preventDefault(); // the parent decides: it unmounts the dialog
      close.current();
    };
    // The dialog box has no padding, so a press on the dialog element itself is on the backdrop.
    const onBackdrop = (e: MouseEvent) => {
      if (e.target === dialog) close.current();
    };
    dialog.addEventListener("cancel", onCancel);
    dialog.addEventListener("mousedown", onBackdrop);
    return () => {
      dialog.removeEventListener("cancel", onCancel);
      dialog.removeEventListener("mousedown", onBackdrop);
      if (dialog.open) dialog.close();
      opener?.focus();
    };
  }, []);

  return (
    <dialog
      ref={ref}
      aria-labelledby={titleId}
      className={drawer ? `${css.dialog} ${css.drawer}` : css.dialog}
      style={{ width }}
    >
      <div className={css.header}>
        <h2 id={titleId} className={css.title}>
          {title}
        </h2>
        <span style={{ display: "flex", alignItems: "center", gap: 8 }}>
          {actions}
          <button type="button" onClick={() => close.current()} className={`btn ${css.close}`} aria-label="Close">
            <Icon name="close" size={16} strokeWidth={2} />
          </button>
        </span>
      </div>
      {children}
    </dialog>
  );
}
