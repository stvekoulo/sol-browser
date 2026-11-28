import { Activity, lazy, Suspense, useEffect, useLayoutEffect, useRef, useState } from 'react';
import { History, PanelTop, Plus, X } from 'lucide-react';
import { PromptInput } from '@/components/agents/prompt-input';
import { EyeTracker } from '@/components/bencho/EyeTracker';
import { Button } from '@/components/motion/button/base';
import { onMessage, send } from './bridge';
import { t, useLang } from './i18n';
import { aiError } from './solAiMessages';
import type { AgentState } from './SolAiTrace';
import SolChatAttachments, { AttachmentActions, type ChatAttachment } from './SolChatAttachments';
import { SolChatHistory, type ChatHistoryState } from './SolChatHistory';
import { SolChatMessages } from './SolChatMessages';
import { useChatUpload } from './useChatUpload';
import type { VoiceState } from './solVoiceState';
import './chat.css';

const SolVoice = lazy(() => import('./SolVoice'));

type ChatState = {
  chat: true;
  ready: boolean;
  signingIn?: boolean;
  account: string;
  busy: boolean;
  error: string | null;
  messages: { from: 'user' | 'assistant'; text: string; files?: string[] }[];
  threadId?: string;
  threadTitle?: string | null;
  historyError?: string | null;
  agent?: AgentState;
  focus?: string;
  voice?: VoiceState;
  autoApproveActions?: boolean;
  attachments?: ChatAttachment[];
  attaching?: boolean;
  attachmentError?: string | null;
};

export default function SolChat() {
  useLang();
  const [state, setState] = useState<ChatState>({
    chat: true, ready: false, account: '', busy: false, error: null, messages: [],
  });
  const [draft, setDraft] = useState('');
  const [visible, setVisible] = useState(true);
  const [historyOpen, setHistoryOpen] = useState(false);
  const [history, setHistory] = useState<ChatHistoryState | null>(null);
  const [context, setContext] = useState({ available: false, enabled: true, title: '' });
  const [dragging, setDragging] = useState(false);
  const drafts = useRef(new Map<string, string>());
  const pending = useRef<{ id: string; key: string; text: string } | null>(null);
  const inputRef = useRef<HTMLTextAreaElement>(null);
  const upload = useChatUpload(state.ready && visible);
  const preparing = !!state.attaching || upload.progress !== null;
  const files = state.attachments ?? [];
  const locked = state.busy || preparing || files.length > 0;
  const draftKey = state.threadId ?? '';

  useLayoutEffect(() => {
    let attempts = 0;
    const retry = window.setInterval(() => {
      if (++attempts < 8) send({ type: 'chat.ready' });
      else window.clearInterval(retry);
    }, 400);
    const off = onMessage(data => {
      if (!data) return;
      const visibility = data as { event?: string; open?: boolean };
      if (visibility.event === 'chat.visibility') {
        setVisible(visibility.open === true);
        return;
      }
      if (visibility.event === 'chat.context') {
        const next = data as typeof context;
        setContext({ available: next.available, enabled: next.enabled, title: next.title });
        return;
      }
      if (visibility.event === 'chat.sent') {
        const entry = pending.current;
        if (entry && (data as { id: string }).id === entry.id) {
          pending.current = null;
          if (drafts.current.get(entry.key) === entry.text) drafts.current.delete(entry.key);
          setDraft(current => current === entry.text ? '' : current);
        }
        return;
      }
      const archive = data as ChatHistoryState;
      if (archive.chatHistory) { setHistory(archive); return; }
      const next = data as ChatState;
      if (next?.chat) { window.clearInterval(retry); setState(next); }
      else if (next?.voice) {
        setState(current =>
          current.voice?.open === next.voice!.open &&
          current.voice?.readAloud === next.voice!.readAloud &&
          current.voice?.error === next.voice!.error
            ? current
            : { ...current, voice: next.voice },
        );
      }
    });
    send({ type: 'chat.ready' });
    return () => { window.clearInterval(retry); off(); };
  }, []);

  useEffect(() => { setDraft(drafts.current.get(draftKey) ?? ''); }, [draftKey]);
  useEffect(() => {
    if (state.ready) return;
    setHistoryOpen(false);
    setHistory(null);
    drafts.current.clear();
    setDraft('');
  }, [state.ready]);

  function changeDraft(value: string) {
    drafts.current.delete(draftKey);
    if (value) drafts.current.set(draftKey, value);
    if (drafts.current.size > 12) drafts.current.delete(drafts.current.keys().next().value!);
    setDraft(value);
  }

  function toggleHistory() {
    if (!historyOpen) { setHistory(null); send({ type: 'chat.history' }); }
    setHistoryOpen(!historyOpen);
  }

  const attach = (files: Iterable<File>) => { if (!state.busy && !preparing && !historyOpen) void upload.add(files); };

  const pickSuggestion = (text: string) => {
    changeDraft(text);
    requestAnimationFrame(() => {
      const el = inputRef.current;
      if (!el) return;
      el.focus();
      el.setSelectionRange(text.length, text.length);
    });
  };

  const action = state.agent?.steps.slice().reverse().find(step => step.status === 'active')?.label;

  const voiceOnly =
    state.ready &&
    state.voice?.open &&
    state.voice.readAloud &&
    !state.voice.error &&
    (!state.error || state.error === 'cancelled') &&
    !state.agent?.approval;

  if (voiceOnly) {
    return (
      <Activity mode={visible ? 'visible' : 'hidden'}>
        <div className="sol-chat sol-chat-voice-only">
          <header className="sol-chat-head sol-voice-head">
            <strong>Sol AI</strong>
            <span className="sol-chat-plan" />
            <button className="pill-action" onClick={() => send({ type: 'voice.close' })}>
              {t('Discussion écrite', 'Written chat')}
            </button>
            <button className="pill-action" aria-label={t('Fermer', 'Close')} title={t('Fermer', 'Close')} onClick={() => send({ type: 'chat.toggle' })}>
              ×
            </button>
          </header>
          <Suspense fallback={null}>
            <SolVoice state={state.voice!} busy={state.busy} approval={false} action={action} />
          </Suspense>
        </div>
      </Activity>
    );
  }

  return (
    <Activity mode={visible ? 'visible' : 'hidden'}>
      <div
        className={`sol-chat${dragging ? ' sol-chat-dragging' : ''}`}
        data-eyt-frame
        onPaste={e => {
          if (state.ready && e.clipboardData.files.length) {
            e.preventDefault();
            attach(e.clipboardData.files);
          }
        }}
        onDragOver={e => {
          if (!e.dataTransfer.types.includes('Files')) return;
          e.preventDefault();
          const canDrop = state.ready && !state.busy && !preparing && !historyOpen;
          e.dataTransfer.dropEffect = canDrop ? 'copy' : 'none';
          if (canDrop) setDragging(true);
        }}
        onDragLeave={e => { if (!(e.relatedTarget instanceof Node) || !e.currentTarget.contains(e.relatedTarget)) setDragging(false); }}
        onDrop={e => {
          e.preventDefault();
          setDragging(false);
          if (state.ready) attach(e.dataTransfer.files);
        }}
      >
        <header className="sol-chat-head">
          {state.voice?.open && (
            <div className="sol-voice-inline">
              <Suspense fallback={null}>
                <SolVoice state={state.voice} busy={state.busy} approval={!!state.agent?.approval} action={action} />
              </Suspense>
            </div>
          )}
          {!!state.messages.length && <EyeTracker className="eyt-inline" size={24} eyeScale={1.5} />}
          <strong>Sol AI</strong>
          <span className="sol-chat-plan" title={state.threadTitle ?? undefined}>{state.ready ? state.threadTitle ?? t('Forfait ChatGPT', 'ChatGPT plan') : ''}</span>
          {state.ready && <>
            <Button type="button" variant="ghost" size="icon" className="sol-chat-icon sol-chat-history-toggle" aria-pressed={historyOpen} aria-label={t('Historique des discussions', 'Chat history')} title={t('Historique des discussions', 'Chat history')} onClick={toggleHistory}><History size={17} /></Button>
            <Button type="button" variant="ghost" size="icon" className="sol-chat-icon sol-chat-new" disabled={locked || !(state.messages.length || draft.trim())} aria-label={t('Nouvelle discussion', 'New chat')} title={t('Nouvelle discussion', 'New chat')} onClick={() => { setHistoryOpen(false); send({ type: 'chat.clear' }); }}><Plus size={18} /></Button>
          </>}
          <Button type="button" variant="ghost" size="icon" className="sol-chat-icon" aria-label={t('Fermer', 'Close')} title={t('Fermer', 'Close')} onClick={() => send({ type: 'chat.toggle' })}><X size={17} /></Button>
        </header>

        {historyOpen && state.ready ? (
          <SolChatHistory data={history} current={state.threadId} locked={locked} allowDelete={!state.busy} onBack={() => setHistoryOpen(false)}
            onOpen={id => { send({ type: 'chat.history.open', id }); setHistoryOpen(false); }} />
        ) : <>
        {state.historyError && <p role="alert" className="sol-chat-error">{state.historyError}</p>}
        <SolChatMessages
          key={state.threadId}
          messages={state.messages}
          busy={state.busy}
          ready={state.ready}
          focus={state.focus}
          agent={state.agent}
          error={state.error}
          voice={state.voice}
          onPickSuggestion={pickSuggestion}
        />

        {state.ready && state.autoApproveActions && (
          <p className="sol-chat-permission" role="status">
            {t('Actions toujours autorisées · modifiable dans Paramètres → Sol', 'Actions always allowed · change in Settings → Sol')}
          </p>
        )}
        {state.ready && (
          <SolChatAttachments
            files={state.attachments ?? []}
            busy={state.busy}
            preparing={preparing}
            progress={upload.progress}
            error={state.attachmentError || upload.error}
            onCancel={upload.cancel}
          />
        )}
        {state.ready && context.available && (
          <button type="button" className="pill-action sol-chat-context" title={context.title} disabled={state.busy}
            aria-pressed={context.enabled} aria-label={t('Utiliser la page active comme contexte', 'Use the active page for context')}
            onClick={() => send({ type: 'chat.context', index: context.enabled ? 0 : 1 })}>
            <PanelTop size={14} aria-hidden /><span>{context.enabled ? `${t('Page active', 'Active page')} · ${context.title}` : t('Contexte de page désactivé', 'Page context off')}</span>
          </button>
        )}
        {state.ready ? (
          <PromptInput
            className="sol-chat-input"
            textareaRef={inputRef}
            value={draft}
            onValueChange={changeDraft}
            minRows={1}
            maxRows={6}
            maxLength={20000}
            placeholder={t('Votre question…', 'Your question…')}
            aria-label={t('Question pour Sol AI', 'Question for Sol AI')}
            disabled={preparing}
            allowEmpty={files.length > 0}
            leadingAction={<AttachmentActions disabled={state.busy || preparing} canCapture={context.available} />}
            loading={state.busy}
            onStop={() => send({ type: 'chat.cancel' })}
            onSubmit={value => {
              if ((!value.trim() && !files.length) || state.busy || preparing) return;
              const id = crypto.randomUUID();
              pending.current = { id, key: draftKey, text: draft };
              send({ type: 'chat.send', input: value, query: id });
            }}
          />
        ) : (
          <div className="sol-chat-connect">
            <p>
              {state.error
                ? aiError(state.error)
                : t('Connectez votre compte ChatGPT pour discuter avec Sol AI.', 'Connect your ChatGPT account to chat with Sol AI.')}
            </p>
            {state.signingIn ? (
              <>
                <p role="status">{t('Terminez la connexion dans le navigateur…', 'Finish signing in through the browser…')}</p>
                <button className="pill-action" onClick={() => send({ type: 'ai.connect.cancel' })}>
                  {t('Annuler', 'Cancel')}
                </button>
              </>
            ) : (
              <button className="pill-action primary" onClick={() => send({ type: 'ai.connect' })}>
                {t('Continuer avec ChatGPT', 'Continue with ChatGPT')}
              </button>
            )}
          </div>
        )}
        </>}
      </div>
    </Activity>
  );
}
