import { Puzzle, ArrowUpRight, Search, Plus, CodeXml, X } from 'lucide-react';
import './extensions.css';
import { useState } from 'react';
import { Button } from '@/components/motion/button/base';
import { Card } from '@/components/motion/card';
import { Switch } from '@/components/motion/switch';
import { send } from './bridge';
import { t } from './i18n';
import { Icon } from './Icons';
import type { Content } from './PopupTypes';

export default function ExtensionsPopup({ content }: { content: Extract<Content, { popup: 'extensions' }> }) {
  const [query, setQuery] = useState('');
  const filter = query.trim().toLowerCase();
  const matches = (name: string) => name.toLowerCase().includes(filter);
  const installed = content.installed.filter(e => matches(e.name));
  const available = content.available.filter(e => matches(e.name + ' ' + e.from));
  const [confirmId, setConfirmId] = useState<string | null>(null);

  return (
    <div
      className="popup extensions-popup"
      onKeyDown={e => {
        if (e.key === 'Escape' && confirmId) {
          e.preventDefault();
          e.stopPropagation();
          setConfirmId(null);
        }
      }}
    >
      <header className="ext-header">
        <Puzzle size={19} />
        <h2>Extensions</h2>
        <button aria-label={t('Fermer','Close')} onClick={() => send({type:'popup.close'})}><X size={16}/></button>
      </header>
      <div className="ext-info">
        {t('Actives dans toutes les sessions sauf en navigation privée. Rechargez les pages après chaque changement.', 'Active across sessions except in private browsing. Reload pages after each change.')}
      </div>
      {content.installed.length + content.available.length > 4 && (
        <label className="ext-search">
          <Search size={16}/>
          <input type="search" value={query} placeholder={t('Rechercher une extension','Search extensions')}
            aria-label={t('Rechercher une extension','Search extensions')}
            onChange={e=>{setQuery(e.target.value);setConfirmId(null)}} />
        </label>
      )}
      {content.devMode && (
        <Button variant="ghost" size="sm" className="row" onClick={() => send({ type: 'extension.folder' })}>
          <span className="row-title">{t('Charger une extension décompressée…', 'Load unpacked extension…')}</span>
        </Button>
      )}
      <div className="popup-list">
        {!filter && !installed.length && <div className="ext-empty">{t('Aucune extension installée', 'No extensions installed')}</div>}
        {filter && !installed.length && !available.length && <div className="ext-empty" role="status">{t('Aucun résultat', 'No results')}</div>}
        {!!installed.length && <h3>{t('Installées','Installed')} <span>{installed.length}</span></h3>}
        {installed.map(e => (
          <Card key={e.id} size="compact" className="sol-extension-card" data-extension={e.id}>
            <div className="sol-extension-heading">
              <div className="setting-text">
                <span className="row-title extension-title">
                  {e.icon && <img src={e.icon} alt="" />}
                  {e.name}
                </span>
                <span className="row-sub">
                  {t(`Version ${e.version}`, `Version ${e.version}`)}
                  {!e.enabled && t(' · Désactivée', ' · Disabled')}
                  {content.devMode && ` · ${e.source ? t('Décompressée', 'Unpacked') : e.store ? 'Store' : t('Locale', 'Local')} · ${e.id}`}
                </span>
              </div>
              <Switch
                className="sol-switch"
                checked={e.enabled}
                ariaLabel={t(`Activer ${e.name}`, `Enable ${e.name}`)}
                onCheckedChange={() => send({ type: 'extension.toggle', id: e.id })}
              />
            </div>
            {e.update && (
              <div className="sol-extension-update">
                <span className="row-sub">
                  {t(`Version ${e.update} disponible, avec de nouveaux accès.`, `Version ${e.update} available, with new access.`)}
                </span>
                <Button variant="ghost" size="sm" className="pill-action primary" onClick={() => send({ type: 'extension.update', id: e.id })}>
                  {t('Mettre à jour', 'Update')}
                </Button>
              </div>
            )}
            <div className="row-actions">
              <Button variant="ghost" size="sm" className={`pill-action${e.pinned ? ' on' : ''}`} aria-pressed={e.pinned} onClick={() => send({ type: 'extension.pin', id: e.id })}>
                {e.pinned ? t('Désépingler', 'Unpin') : t('Épingler', 'Pin')}
              </Button>
              {e.page && e.enabled && (
                <Button variant="ghost" size="sm" className="pill-action" onClick={() => send({ type: 'extension.show', id: e.id })}>
                  {t('Ouvrir', 'Open')}
                </Button>
              )}
              {e.options && e.enabled && (
                <Button variant="ghost" size="sm" className="pill-action" onClick={() => send({ type: 'extension.options', id: e.id })}>
                  {t('Réglages', 'Settings')}
                </Button>
              )}
              {content.devMode && e.enabled && (
                <Button variant="ghost" size="sm" className="pill-action" onClick={() => send({ type: 'extension.inspect', id: e.id })}>
                  {t('Inspecter', 'Inspect')}
                </Button>
              )}
              <Button variant="ghost" size="sm" className="pill-action" onClick={() => send({ type: 'extension.reload', id: e.id })}>
                <Icon name="reload" d="" size={13} />
                {t('Recharger', 'Reload')}
              </Button>
              {confirmId === e.id ? (
                <>
                  <Button variant="ghost" size="sm" className="pill-action" onClick={() => setConfirmId(null)}>
                    {t('Annuler', 'Cancel')}
                  </Button>
                  <Button
                    variant="ghost"
                    size="sm"
                    className="pill-action danger sol-remove-extension"
                    onClick={() => {
                      setConfirmId(null);
                      send({ type: 'extension.remove', id: e.id });
                    }}
                  >
                    {t('Confirmer', 'Confirm')}
                  </Button>
                </>
              ) : (
                <Button variant="ghost" size="sm" className="pill-action sol-remove-extension" onClick={() => setConfirmId(e.id)}>
                  {t('Retirer', 'Remove')}
                </Button>
              )}
            </div>
          </Card>
        ))}
        {!!available.length && <h3>{t('Dans vos autres navigateurs','From your other browsers')} <span>{available.length}</span></h3>}
        {available.map(e => (
          <div key={e.id} className="sol-extension-available">
            <span aria-hidden="true" className="ext-logo">
              <Puzzle size={19}/>
              {e.icon && <img src={e.icon} alt="" onError={event => { event.currentTarget.hidden = true; }} />}
            </span>
            <span className="setting-text" title={e.name}>
              <span className="row-title">{e.name}</span>
              <span className="row-sub">{e.from}</span>
            </span>
            <Button variant="ghost" size="sm" className="pill-action" onClick={() => send({ type: 'extension.add', id: e.id })}>
              <Plus size={13}/>{t('Ajouter', 'Add')}
            </Button>
          </div>
        ))}
      </div>
      <div className="ext-stores">
        <button onClick={() => send({ type: 'extension.addons' })}>Microsoft Edge Add-ons <ArrowUpRight size={15}/></button>
        <button onClick={() => send({ type: 'extension.store' })}>Chrome Web Store <ArrowUpRight size={15}/></button>
      </div>
      <Button variant="ghost" size="sm" className="row" aria-pressed={!!content.devMode} onClick={() => send({ type: 'extension.devmode' })}>
        <CodeXml size={16}/><span className="row-title">{t('Mode développeur', 'Developer mode')}</span>
        <span className="row-pill">{content.devMode ? t('Activé', 'On') : t('Désactivé', 'Off')}</span>
      </Button>
      {content.installed.some(e => e.store) && (
        <Button variant="ghost" size="sm" className="row" disabled={content.updates === 'checking'} onClick={() => send({ type: 'extensions.update' })}>
          <span className="row-title">
            {content.updates === 'checking'
              ? t('Recherche de mises à jour…', 'Checking for updates…')
              : content.updates === 'failed'
                ? t('Recherche interrompue · Réessayer', 'Check interrupted · Retry')
                : content.updates === 'current' || content.updates === 'updated'
                  ? t('Extensions à jour · Rechercher à nouveau', 'Extensions up to date · Check again')
                  : t('Rechercher les mises à jour', 'Check for updates')}
          </span>
        </Button>
      )}
    </div>
  );
}
