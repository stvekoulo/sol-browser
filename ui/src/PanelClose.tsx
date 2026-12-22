import { X } from 'lucide-react';
import { send } from './bridge';
import { t } from './i18n';

export default function PanelClose({ onClick = () => send({ type: 'popup.close' }) }: { onClick?: () => void }) {
  return (
    <button type="button" className="panel-close" aria-label={t('Fermer', 'Close')} title={t('Fermer', 'Close')} onClick={onClick}>
      <X size={15} strokeWidth={1.75} aria-hidden />
    </button>
  );
}
