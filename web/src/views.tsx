import { ActionIcon, Button, Group, Menu, Modal, Stack, Text, TextInput } from '@mantine/core';
import { IconBookmark, IconTrash } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useLocation } from 'react-router';
import { client, unwrap, useChange } from './api';
import { ErrorMessage } from './ui';

export const useViews = () => useQuery({ queryKey: ['views'], queryFn: () => unwrap(client.GET('/api/views')) });

/** Personal views: a page with its filters, saved under a name. Only you see them. */
export function ViewsMenu() {
  const location = useLocation();
  const views = useViews();
  const [naming, setNaming] = useState(false);
  const [name, setName] = useState('');
  const add = useChange(() => unwrap(client.POST('/api/views', { body: { name, page: location.pathname, query: location.search.replace(/^\?/, '') } })), 'views');
  const remove = useChange((id: number) => unwrap(client.DELETE('/api/views/{id}', { params: { path: { id } } })), 'views');
  return (
    <>
      <Menu position="bottom-end" withinPortal>
        <Menu.Target><Button variant="default" leftSection={<IconBookmark size={16} aria-hidden />}>Views</Button></Menu.Target>
        <Menu.Dropdown miw={260}>
          <Menu.Item onClick={() => { setName(''); add.reset(); setNaming(true); }}>Save this view…</Menu.Item>
          <Menu.Divider />
          {(views.data ?? []).length === 0 && <Menu.Label>No saved views yet</Menu.Label>}
          {(views.data ?? []).map((v) => (
            <Group key={v.id} gap={4} wrap="nowrap" pr={4}>
              <Menu.Item component={Link} to={`${v.page}${v.query ? `?${v.query}` : ''}`} style={{ flex: 1 }}>{v.name}</Menu.Item>
              <ActionIcon variant="subtle" color="gray" aria-label={`Remove view ${v.name}`} onClick={() => remove.mutate(v.id)}><IconTrash size={14} aria-hidden /></ActionIcon>
            </Group>
          ))}
        </Menu.Dropdown>
      </Menu>
      {remove.error && <ErrorMessage error={remove.error} />}
      <Modal opened={naming} onClose={() => setNaming(false)} title="Save this view">
        <form onSubmit={(e) => { e.preventDefault(); add.mutate(undefined, { onSuccess: () => setNaming(false) }); }}>
          <Stack>
            <Text size="sm" c="dimmed">This page with its current filters. Only you see your views; anyone you send the address to sees only what they may see.</Text>
            <TextInput label="Name" value={name} onChange={(e) => setName(e.currentTarget.value)} maxLength={80} required data-autofocus />
            {add.error && <ErrorMessage error={add.error} />}
            <Group justify="flex-end"><Button variant="default" onClick={() => setNaming(false)}>Cancel</Button><Button type="submit" loading={add.isPending}>Save</Button></Group>
          </Stack>
        </form>
      </Modal>
    </>
  );
}
