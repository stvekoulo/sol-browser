import { useEffect, useState } from 'react';
import { Button } from '@/components/motion/button/base';
import { send } from './bridge';
import { t } from './i18n';
import { Icon } from './Icons';

export type WorkspaceContent = {
  popup: 'workspaces';
  error: string;
  canSave: boolean;
  items: { id: string; name: string; count: number; updated: string }[];
};

export default function WorkspaceSnapshots({ content }: { content: WorkspaceContent }) {
  const [name, setName] = useState('');
  const [deleting, setDeleting] = useState('');

  useEffect(() => {
    if (!deleting) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        e.stopPropagation();
        setDeleting('');
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [deleting]);

  return (
    <section className="popup name-form">
      <h2 className="name-form-title">{t('Espaces de travail', 'Workspaces')}</h2>
      <p className="row-hint">
        {t(
          'Retrouvez vos onglets, groupes, vues scindées et maquettes. La restauration ajoute les onglets à la fenêtre actuelle.',
          'Restore tabs, groups, splits and mockups. Restoring adds tabs to the current window.',
        )}
      </p>
      {content.canSave && (
        <form
          className="inline-form"
          onSubmit={e => {
            e.preventDefault();
            if (name.trim()) {
              send({ type: 'workspace.save', title: name.trim() });
              setName('');
            }
          }}
        >
          <input
            className="sol-field"
            aria-label={t('Nom de l’espace', 'Workspace name')}
            maxLength={80}
            value={name}
            onChange={e => setName(e.target.value)}
            placeholder={t('Mon projet', 'My project')}
          />
          <Button variant="ghost" size="sm" type="submit" className="pill-action primary" disabled={!name.trim()}>
            {t('Enregistrer', 'Save')}
          </Button>
        </form>
      )}
      {content.error && <p className="row-sub" role="alert">{content.error}</p>}
      <div className="popup-list">
        {content.items.map(w => (
          <div key={w.id}>
            <div className="profile-row">
              <Button variant="ghost" size="sm" className="row" onClick={() => send({ type: 'workspace.restore', id: w.id })}>
                <span className="row-title">{w.name}</span>
                <span className="row-sub">
                  {w.count} {w.count === 1 ? t('onglet', 'tab') : t('onglets', 'tabs')}
                </span>
              </Button>
              <Button variant="ghost" size="sm" className="profile-delete" aria-label={t(`Supprimer ${w.name}`, `Delete ${w.name}`)} title={t('Supprimer', 'Delete')} onClick={() => setDeleting(w.id)}>
                <Icon name="delete" size={14} />
              </Button>
            </div>
            {deleting === w.id && (
              <div className="session-confirm">
                <p className="row-hint">{t('Supprimer cet espace ? Vos onglets ouverts restent en place.', 'Delete this workspace? Your open tabs stay in place.')}</p>
                <Button
                  variant="ghost"
                  size="sm"
                  className="pill-action danger"
                  onClick={() => {
                    send({ type: 'workspace.delete', id: w.id });
                    setDeleting('');
                  }}
                >
                  {t('Supprimer', 'Delete')}
                </Button>
                <Button variant="ghost" size="sm" className="pill-action" onClick={() => setDeleting('')}>
                  {t('Annuler', 'Cancel')}
                </Button>
              </div>
            )}
          </div>
        ))}
      </div>
      {!content.items.length && <p className="row-hint">{t('Aucun espace enregistré.', 'No saved workspaces.')}</p>}
    </section>
  );
}
