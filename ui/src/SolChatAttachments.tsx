import { Camera, FileText, Paperclip, X } from 'lucide-react';
import { Button } from '@/components/motion/button/base';
import { send } from './bridge';
import { t } from './i18n';

export type ChatAttachment = { id: string; name: string; image?: string | null; size?: number };

export function AttachmentActions({ disabled, canCapture }: { disabled: boolean; canCapture: boolean }) {
  return <>
    <Button type="button" variant="ghost" size="icon" className="sol-chat-icon" disabled={disabled} title={t('Ajouter des images, PDF, Word ou fichiers texte', 'Add images, PDF, Word or text files')} aria-label={t('Joindre des fichiers', 'Attach files')} onClick={() => send({ type: 'chat.attach' })}><Paperclip size={16} /></Button>
    <Button type="button" variant="ghost" size="icon" className="sol-chat-icon" disabled={disabled || !canCapture} title={t('Capturer la partie visible de la page', 'Capture the visible page')} aria-label={t('Joindre une capture de la page', 'Attach a page screenshot')} onClick={() => send({ type: 'chat.capture' })}><Camera size={16} /></Button>
  </>;
}

export default function SolChatAttachments({ files, busy, preparing, progress, error, onCancel }: {
  files: ChatAttachment[]; busy: boolean; preparing: boolean; progress: { current: number; total: number } | null;
  error?: string | null; onCancel: () => void;
}) {
  if (!files.length && !preparing && !error) return null;
  return <div className="sol-chat-attachments">
    {files.length > 0 && <ul aria-label={t('Pièces jointes', 'Attachments')} className="sol-chat-file-list">
      {files.map(file => <li key={file.id} className="sol-chat-file">
        {file.image ? <img src={file.image} alt="" /> : <FileText size={16} aria-hidden />}
        <span title={file.size === undefined ? file.name : `${file.name} · ${new Intl.NumberFormat(t('fr', 'en'), { style: 'unit', unit: 'kilobyte', maximumFractionDigits: 1 }).format(file.size / 1024)}`}>{file.name}</span>
        <Button type="button" variant="ghost" size="icon" className="sol-chat-icon" disabled={busy || preparing} aria-label={t(`Retirer ${file.name}`, `Remove ${file.name}`)} onClick={() => send({ type: 'chat.detach', id: file.id })}><X size={14} /></Button>
      </li>)}
    </ul>}
    {preparing && <div className="sol-chat-file-progress">
      <span role="status">{progress ? t(`Préparation du fichier ${progress.current} sur ${progress.total}…`, `Preparing file ${progress.current} of ${progress.total}…`) : t('Préparation des pièces jointes…', 'Preparing attachments…')}</span>
      <button type="button" className="pill-action" onClick={onCancel}>{t('Annuler', 'Cancel')}</button>
    </div>}
    {error && <p role="alert" className="sol-chat-error sol-chat-file-error">{error}</p>}
    {files.length > 0 && <p className="sol-chat-permission">{t('Les fichiers joints sont envoyés à ChatGPT avec votre message.', 'Attachments are sent to ChatGPT with your message.')}</p>}
  </div>;
}
