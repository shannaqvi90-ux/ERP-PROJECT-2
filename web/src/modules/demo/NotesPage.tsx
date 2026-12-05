import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { api, ApiError } from "../../kernel/api";
import { useI18n } from "../../kernel/i18n";
import { useSession } from "../../kernel/session";
import { SkeletonRows, toast } from "../../kernel/ui";

type Note = { id: string; title: string; body: string; createdAt: string };

/** The team's notes: write one (Alt+N focuses the title; Ctrl+Enter saves) and read the latest. This module can be switched off per workspace. */
export function NotesPage() {
  const { t, format } = useI18n();
  const { can } = useSession();
  const [notes, setNotes] = useState<Note[] | null>(null);
  const [title, setTitle] = useState("");
  const [body, setBody] = useState("");
  const [error, setError] = useState<string | null>(null);
  const titleRef = useRef<HTMLInputElement>(null);

  const load = useCallback(async (signal?: AbortSignal) => {
    const result = await api<{ notes: Note[] }>("GET", "/api/demo/notes", undefined, { signal });
    setNotes(result.notes);
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    load(controller.signal).catch(() => {
      if (!controller.signal.aborted) setError(t("demo.notes.failed"));
    });
    return () => controller.abort();
  }, [load, t]);

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.altKey && event.code === "KeyN") {
        event.preventDefault();
        titleRef.current?.focus();
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  const save = async (event?: FormEvent) => {
    event?.preventDefault();
    setError(null);
    if (!title.trim()) {
      setError(t("demo.notes.titleRequired"));
      titleRef.current?.focus();
      return;
    }
    try {
      await api("POST", "/api/demo/notes", { title, body });
      setTitle("");
      setBody("");
      toast(t("demo.notes.saved"), "success");
      await load();
      titleRef.current?.focus();
    } catch (failure) {
      setError(failure instanceof ApiError ? failure.message : t("demo.notes.failed"));
    }
  };

  return (
    <section>
      <div className="screen-header">
        <h1>{t("demo.notes.title")}</h1>
      </div>
      {can("demo.notes.create") && (
        <form
          onSubmit={(event) => void save(event)}
          onKeyDown={(event) => {
            if (event.ctrlKey && event.key === "Enter") void save();
          }}
        >
          <label>
            {t("demo.notes.noteTitle")}
            <input ref={titleRef} value={title} maxLength={200} onChange={(event) => setTitle(event.target.value)} aria-invalid={error !== null && !title.trim()} />
          </label>
          <label>
            {t("demo.notes.noteBody")}
            <textarea value={body} maxLength={4000} rows={3} onChange={(event) => setBody(event.target.value)} />
          </label>
          <button type="submit">{t("demo.notes.add")}</button>
        </form>
      )}
      {error && <p role="alert">{error}</p>}
      {!notes ? (
        <SkeletonRows label={t("demo.notes.loading")} />
      ) : notes.length === 0 ? (
        <p className="muted">{t("demo.notes.empty")}</p>
      ) : (
        <table className="grid">
          <thead>
            <tr>
              <th scope="col">{t("demo.notes.noteTitle")}</th>
              <th scope="col">{t("demo.notes.noteBody")}</th>
              <th scope="col">{t("demo.notes.written")}</th>
            </tr>
          </thead>
          <tbody>
            {notes.map((note) => (
              <tr key={note.id}>
                <td>{note.title}</td>
                <td>{note.body}</td>
                <td>{format.dateTime(note.createdAt)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}
