import { Button, Card, Group, NativeSelect, Stack, Text, TextInput } from '@mantine/core';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { client, unwrap, useChange, type Setting } from '../api';
import { ErrorMessage, Loaded, Page } from '../ui';

export function SettingsPage() {
  const [organisationId, setOrganisation] = useState<number>();
  const organisations = useQuery({ queryKey: ['all-organisations'], queryFn: () => unwrap(client.GET('/api/admin/organisations')) });
  const settings = useQuery({ queryKey: ['settings', organisationId], queryFn: () => unwrap(client.GET('/api/settings', { params: { query: { organisationId } } })) });
  return (
    <Page title="Settings" description="Shared by all users. An organisation uses the global value unless it has its own.">
      {!!organisations.data?.length && (
        <NativeSelect label="Applies to" maw={320} value={organisationId ?? ''} onChange={(e) => setOrganisation(e.currentTarget.value ? Number(e.currentTarget.value) : undefined)}
          data={[{ value: '', label: 'All organisations' }, ...organisations.data.map((o) => ({ value: String(o.id), label: o.login }))]} />
      )}
      <Loaded query={settings}>
        {(list) => <Stack>{list.map((s) => <SettingCard key={`${organisationId}/${s.key}/${s.value}/${s.isOverridden}`} setting={s} organisationId={organisationId} />)}</Stack>}
      </Loaded>
    </Page>
  );
}

function SettingCard({ setting, organisationId }: { setting: Setting; organisationId?: number }) {
  const [value, setValue] = useState(setting.value);
  const save = useChange((next: string | null) => unwrap(client.PUT('/api/settings/{key}', { params: { path: { key: setting.key }, query: { organisationId } }, body: { value: next } })), 'settings');
  const source = organisationId ? 'global' : 'default';
  return (
    <Card withBorder component="form" onSubmit={(e) => { e.preventDefault(); save.mutate(value); }}>
      <Stack gap="xs">
        <Group align="flex-end">
          <TextInput label={setting.label} description={setting.description} value={value} onChange={(e) => setValue(e.currentTarget.value)} style={{ flex: '1 1 320px' }} />
          <Button type="submit" disabled={value.trim() === setting.value} loading={save.isPending} aria-label={`Save ${setting.label}`}>Save</Button>
          {setting.isOverridden && <Button variant="default" onClick={() => save.mutate(null)}>Restore {setting.inherited}</Button>}
        </Group>
        <Text size="xs" c="dimmed">{setting.isOverridden ? `Changed. The ${source} value is ${setting.inherited}.` : `Uses the ${source} value.`}</Text>
        {save.error && <ErrorMessage error={save.error} />}
      </Stack>
    </Card>
  );
}
