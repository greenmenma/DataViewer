import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Navigate, useParams, useSearchParams } from 'react-router';
import { apiSend } from '../../../api/client';
import { useFeedback } from '../../../ui/Feedback';
import { Loaded } from '../../../ui/Loaded';
import { useAdminQuery } from '../shared/api';
import { EmptyItems } from '../shared/ItemList';
import { MenuEditor } from './MenuEditor';
import { MenuTree } from './MenuTree';
import { flatten, MENUS, type MenuItem, type MenuPosition } from './hierarchy';

const createMenu = (parent?: MenuItem): MenuItem => ({
  id: '',
  version: 0,
  value: {
    parentId: parent?.id ?? null,
    sortOrder: 0,
    name: '',
    description: '',
    backColor: parent?.value.backColor ?? '#2f7d5b',
    foreColor: parent?.value.foreColor ?? '#ffffff',
    iconId: 'builtin:folder',
    linkType: 'page',
    target: `${parent?.value.target ?? ''}/`,
  },
});

export function MenusPage() {
  return <Loaded query={useAdminQuery<MenuItem[]>('menus')}>{(items) => <Content items={items} />}</Loaded>;
}

function Content({ items }: { items: MenuItem[] }) {
  const { id } = useParams();
  const [search] = useSearchParams();
  const queryClient = useQueryClient();
  const { confirm } = useFeedback();
  const [isDirty, setIsDirty] = useState(false);
  const [isMoving, setIsMoving] = useState(false);

  const parent = items.find((x) => x.id === search.get('parent'));
  const selected = id === 'new' ? createMenu(parent) : items.find((x) => x.id === id);
  const first = flatten(items)[0];
  if (!selected && first) {
    return <Navigate to={`${MENUS}/${first.id}`} replace />;
  }

  const move = async (item: MenuItem, position: MenuPosition) => {
    setIsMoving(true);
    try {
      await apiSend('PUT', `api/admin/menus/${item.id}/position`, { ...position, version: item.version });
    } catch (error) {
      await confirm({
        title: '移動できませんでした',
        body: <p>{error instanceof Error ? error.message : ''} 最新の内容を読み込みます。</p>,
      });
    } finally {
      await queryClient.invalidateQueries();
      setIsMoving(false);
    }
  };

  return (
    <div className="split-page">
      <MenuTree
        items={items}
        selected={selected}
        canMove={!isDirty && !isMoving}
        onMove={(item, position) => void move(item, position)}
      />
      {selected ? (
        <MenuEditor
          key={selected.id || `new:${parent?.id ?? ''}`}
          item={selected}
          parentName={items.find((x) => x.id === selected.value.parentId)?.value.name}
          descendantCount={selected.id ? flatten(items, selected.id).length : 0}
          onDirtyChange={setIsDirty}
        />
      ) : (
        <EmptyItems title="メニューがまだありません" body="「メニューを追加」から、最初に表示するボタンを登録してください。" />
      )}
    </div>
  );
}
