import { sql } from '@codemirror/lang-sql';
import { basicSetup, EditorView } from 'codemirror';
import { useEffect, useLayoutEffect, useRef } from 'react';
import type { SqlEditorProps } from './SqlEditor';

const theme = EditorView.theme({
  '&': { minHeight: '120px', maxHeight: '320px', fontSize: '13px' },
  '&.cm-focused': { outline: '2px solid var(--blue)', outlineOffset: '1px' },
  '.cm-scroller': { fontFamily: 'Consolas, Menlo, monospace', overflow: 'auto' },
  '.cm-gutters': { backgroundColor: 'var(--band)', color: 'var(--muted)', borderRight: '1px solid var(--rule)' },
  '.cm-activeLine, .cm-activeLineGutter': { backgroundColor: 'transparent' },
});

export default function SqlEditorView({ value, onChange, ...attributes }: SqlEditorProps) {
  const host = useRef<HTMLDivElement>(null);
  const view = useRef<EditorView>(null);
  const latest = useRef(onChange);

  useLayoutEffect(() => {
    latest.current = onChange;
  });

  useLayoutEffect(() => {
    const editor = new EditorView({
      parent: host.current!,
      extensions: [
        basicSetup,
        sql(),
        theme,
        EditorView.lineWrapping,
        EditorView.updateListener.of((update) => {
          if (update.docChanged) {
            latest.current(update.state.doc.toString());
          }
        }),
      ],
    });
    view.current = editor;
    return () => editor.destroy();
  }, []);

  // 保存や復元など、外から内容が変わったときだけ書き換える
  useLayoutEffect(() => {
    const editor = view.current!;
    if (editor.state.doc.toString() !== value) {
      editor.dispatch({ changes: { from: 0, to: editor.state.doc.length, insert: value } });
    }
  }, [value]);

  useEffect(() => {
    const content = view.current!.contentDOM;
    for (const [name, attribute] of Object.entries(attributes)) {
      if (attribute === undefined) {
        content.removeAttribute(name);
      } else {
        content.setAttribute(name, String(attribute));
      }
    }
  });

  return <div ref={host} className="sql-editor" />;
}
