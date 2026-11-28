import { useState } from 'react';
import { ArrowLeft, Search, Trash2 } from 'lucide-react';
import { Button } from '@/components/motion/button/base';
import { Input } from '@/components/motion/input';
import { send } from './bridge';
import { t } from './i18n';

export type ChatHistoryItem = { id: string; title: string; updated: string };
export type ChatHistoryState = { chatHistory: true; items: ChatHistoryItem[]; error?: string | null };
const searchable = (value: string) => value.normalize('NFD').replace(/\p{Diacritic}/gu, '').toLocaleLowerCase();

export function SolChatHistory({ data, current, locked, allowDelete, onBack, onOpen }: {
  data: ChatHistoryState | null; current?: string; locked: boolean; allowDelete: boolean;
  onBack: () => void; onOpen: (id: string) => void;
}) {
  const [search, setSearch] = useState('');
  const [confirm, setConfirm] = useState<string | null>(null);
  const query = searchable(search.trim());
  const items = data?.items.filter(item => searchable(item.title).includes(query)) ?? [];
  const dateFormat = new Intl.DateTimeFormat(t('fr', 'en'), { dateStyle: 'medium' });
  return <section className="sol-chat-history" aria-label={t('Historique des discussions', 'Chat history')} onKeyDown={event => { if (event.key === 'Escape') onBack(); }}>
    <div className="sol-chat-history-head">
      <Button type="button" variant="ghost" size="icon" className="sol-chat-icon" aria-label={t('Retour à la discussion', 'Back to the chat')} onClick={onBack}><ArrowLeft size={16} /></Button>
      <h2>{t('Historique', 'History')}</h2>
    </div>
    <Input type="search" autoFocus value={search} onChange={setSearch} placeholder={t('Rechercher une discussion', 'Search conversations')} aria-label={t('Rechercher une discussion', 'Search conversations')} leftIcon={<Search size={15} />} reserveErrorLine={false} />
    {data?.error && <p role="alert" className="sol-chat-error">{data.error}</p>}
    {!items.length && <p className="sol-chat-error" role="status">{!data ? t('Chargement…', 'Loading…') : search.trim() ? t('Aucune discussion correspondante.', 'No matching conversations.') : t('Vos discussions enregistrées apparaîtront ici.', 'Your saved conversations will appear here.')}</p>}
    <ul className="sol-chat-history-list">
      {items.map(item => <li key={item.id}>
        <div className="sol-chat-history-row">
          <Button type="button" variant="ghost" className="sol-chat-history-open" aria-current={current === item.id ? 'true' : undefined} disabled={locked && current !== item.id} onClick={() => onOpen(item.id)}>
            <span title={item.title}>{item.title}</span><time dateTime={item.updated}>{dateFormat.format(new Date(item.updated))}</time>
          </Button>
          <Button type="button" variant="ghost" size="icon" className="sol-chat-icon" disabled={!allowDelete || locked && current === item.id} aria-label={t(`Supprimer ${item.title}`, `Delete ${item.title}`)} onClick={() => setConfirm(item.id)}><Trash2 size={15} /></Button>
        </div>
        {confirm === item.id && <div className="sol-chat-history-confirm">
          <span>{t('Supprimer cette discussion ?', 'Delete this conversation?')}</span>
          <button type="button" className="pill-action" onClick={() => setConfirm(null)}>{t('Annuler', 'Cancel')}</button>
          <button type="button" className="pill-action" onClick={() => { send({ type: 'chat.history.delete', id: item.id }); setConfirm(null); }}>{t('Supprimer', 'Delete')}</button>
        </div>}
      </li>)}
    </ul>
  </section>;
}
