import { Bold, Code, FileSymlink, Heading, Italic, Link, List, ListTodo, Paperclip, Quote, Table } from 'lucide-react';
import type { RefObject } from 'react';
import { Button } from '@/components/motion/button/base';
import { send } from './bridge';
import { t } from './i18n';

export function insertNote(
  editor: HTMLTextAreaElement | null,
  change: (text: string) => void,
  before: string,
  after = '',
  fallback = '',
  replace = false,
) {
  if (!editor) return;
  const { selectionStart: start, selectionEnd: end, value } = editor;
  const selected = replace ? fallback : value.slice(start, end) || fallback;
  change(value.slice(0, start) + before + selected + after + value.slice(end));
  requestAnimationFrame(() => {
    editor.focus();
    editor.setSelectionRange(start + before.length, start + before.length + selected.length);
  });
}

export default function NoteToolbar({
  editor,
  change,
  reference,
}: {
  editor: RefObject<HTMLTextAreaElement | null>;
  change: (text: string) => void;
  reference: () => void;
}) {
  const tools = [
    { label: t('Gras · Ctrl+B', 'Bold · Ctrl+B'), icon: Bold, before: '**', after: '**' },
    { label: t('Italique · Ctrl+I', 'Italic · Ctrl+I'), icon: Italic, before: '_', after: '_' },
    { label: t('Titre', 'Heading'), icon: Heading, before: '\n## ' },
    { label: t('Liste', 'List'), icon: List, before: '\n- ' },
    { label: t('Liste de tâches', 'Checklist'), icon: ListTodo, before: '\n- [ ] ' },
    { label: t('Citation', 'Quote'), icon: Quote, before: '\n> ' },
    { label: t('Code', 'Code'), icon: Code, before: '\n```\n', after: '\n```' },
    { label: t('Lien', 'Link'), icon: Link, before: '[', after: '](https://)' },
    {
      label: t('Tableau', 'Table'),
      icon: Table,
      before: t('\n| Colonne | Valeur |\n| --- | --- |\n| ', '\n| Column | Value |\n| --- | --- |\n| '),
      after: ' | |\n',
    },
  ];

  return (
    <div className="note-format" role="toolbar" aria-label={t('Mise en forme', 'Formatting')}>
      {tools.map(tool => (
        <Button
          variant="ghost"
          size="icon"
          key={tool.label}
          className="notes-tool"
          title={tool.label}
          aria-label={tool.label}
          onMouseDown={e => e.preventDefault()}
          onClick={() => insertNote(editor.current, change, tool.before, tool.after, t('texte', 'text'))}
        >
          <tool.icon size={16} strokeWidth={1.75} aria-hidden />
        </Button>
      ))}
      <Button
        variant="ghost"
        size="icon"
        className="notes-tool"
        title={t('Lier une note', 'Link a note')}
        aria-label={t('Lier une note', 'Link a note')}
        onClick={reference}
      >
        <FileSymlink size={16} strokeWidth={1.75} aria-hidden />
      </Button>
      <Button
        variant="ghost"
        size="icon"
        className="notes-tool"
        title={t('Joindre un fichier', 'Attach a file')}
        aria-label={t('Joindre un fichier', 'Attach a file')}
        onClick={() => send({ type: 'notes.attach' })}
      >
        <Paperclip size={16} strokeWidth={1.75} aria-hidden />
      </Button>
    </div>
  );
}
