import { send } from './bridge';
import { t } from './i18n';

const MAX_NOTE_BLOB_BYTES = 20 * 1024 * 1024;

export function attachNoteBlob(
  blob: Blob,
  name: string,
  id: string,
  onError?: (message: string) => void,
): boolean {
  if (blob.size > MAX_NOTE_BLOB_BYTES) {
    onError?.(t('Ce fichier dépasse la limite de 20 Mo.', 'This file exceeds the 20 MB limit.'));
    return false;
  }
  const reader = new FileReader();
  reader.onload = () => {
    onError?.('');
    const result = String(reader.result);
    send({ type: 'notes.attach', id, title: name, input: result.slice(result.indexOf(',') + 1) });
  };
  reader.onerror = () => {
    onError?.(t('Impossible de lire la pièce jointe.', 'Could not read the attachment.'));
  };
  reader.readAsDataURL(blob);
  return true;
}
