import { useEffect, useRef, useState } from 'react';
import { onMessage, send } from './bridge';
import { t } from './i18n';

const MaxFileBytes = 30 * 1024 * 1024;

function readFile(file: File, signal: AbortSignal) {
  if (file.size > MaxFileBytes) return Promise.resolve('');
  return new Promise<string>(resolve => {
    const reader = new FileReader();
    const abort = () => reader.abort();
    signal.addEventListener('abort', abort, { once: true });
    reader.onloadend = () => {
      signal.removeEventListener('abort', abort);
      resolve(typeof reader.result === 'string' ? reader.result : '');
    };
    reader.readAsDataURL(file);
  });
}

function postFile(name: string, input: string, signal: AbortSignal) {
  const id = crypto.randomUUID();
  return new Promise<boolean>(resolve => {
    const finish = (proceed: boolean) => {
      remove();
      window.clearTimeout(timeout);
      signal.removeEventListener('abort', abort);
      resolve(proceed);
    };
    const abort = () => finish(false);
    const remove = onMessage(data => {
      const response = data as { event?: string; id?: string; proceed?: boolean };
      if (response.event === 'chat.file.complete' && response.id === id) finish(response.proceed === true);
    });
    const timeout = window.setTimeout(abort, 90_000);
    signal.addEventListener('abort', abort, { once: true });
    send({ type: 'chat.file', id: name, input, query: id });
  });
}

export function useChatUpload(available: boolean) {
  const active = useRef<AbortController | null>(null);
  const [progress, setProgress] = useState<{ current: number; total: number } | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (available || !active.current) return;
    active.current.abort();
    send({ type: 'chat.attach.cancel' });
  }, [available]);

  async function add(files: Iterable<File>) {
    if (!available || active.current) return;
    const selected = Array.from(files);
    if (!selected.length) return;
    const batch = selected.slice(0, 8);
    setError(selected.length > batch.length ? t('Seuls les 8 premiers fichiers ont été pris en compte.', 'Only the first 8 files were accepted for preparation.') : null);
    const controller = new AbortController();
    active.current = controller;
    const { signal } = controller;
    send({ type: 'chat.attach.reset' });
    try {
      for (const [index, file] of batch.entries()) {
        setProgress({ current: index + 1, total: batch.length });
        const input = await readFile(file, signal);
        if (signal.aborted) break;
        const name = file.name || `capture.${file.type.split('/')[1] || 'png'}`;
        if (!await postFile(name, input, signal)) {
          if (!signal.aborted) setError(t('La préparation du lot a été interrompue. Les fichiers déjà ajoutés sont conservés.', 'File preparation was interrupted. The files already added are kept.'));
          break;
        }
      }
    } finally {
      if (active.current === controller) { active.current = null; setProgress(null); }
    }
  }

  return { add, progress, error, cancel() {
    active.current?.abort();
    send({ type: 'chat.attach.cancel' });
  } };
}
