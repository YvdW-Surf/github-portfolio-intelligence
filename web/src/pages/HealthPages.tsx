import { Alert, Badge, Button, Card, Group, Modal, NativeSelect, NumberInput, Stack, Switch, Table, Text, Title, UnstyledButton } from '@mantine/core';
import { IconAlertTriangle, IconCircleCheck, IconCircleX, IconHeartbeat, IconMinus, type Icon } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { client, unwrap, useChange, type HealthIndicator, type IndicatorResult, type Repository, type RepositoryHealth, type RepositoryRole } from '../api';
import { ErrorMessage, Loaded, number } from '../ui';

export const useHealth = () => useQuery({ queryKey: ['data', 'health'], queryFn: () => unwrap(client.GET('/api/repository-health')) });

export const roleLabels: Record<RepositoryRole, string> = { Code: 'Code', Planning: 'Planning', Fork: 'Fork', Infrastructure: 'Infrastructure' };

export const indicatorLabels: Record<HealthIndicator, string> = {
  RecentCommit: 'Recent default-branch commit',
  CiPassing: 'Own workflows passing',
  RecentSuccessfulRun: 'Recent successful workflow',
  RelatedToProject: 'Related to a project',
  ReleaseAvailable: 'Release available',
};

const resultLabels: Record<IndicatorResult, [label: string, icon: Icon, color: string]> = {
  Met: ['Met', IconCircleCheck, 'var(--state-healthy)'],
  Partly: ['Half', IconAlertTriangle, 'var(--state-warning)'],
  NotMet: ['Not met', IconCircleX, 'var(--state-critical)'],
  Unknown: ['Unknown', IconMinus, 'var(--flow-todo)'],
  Off: ['Switched off', IconMinus, 'var(--flow-todo)'],
  NotApplicable: ['Does not apply', IconMinus, 'var(--flow-todo)'],
};

export type HealthBand = 'Healthy' | 'NeedsCare' | 'Poor' | 'None';

/** Bands for reading a score at a glance; the score itself always opens into its calculation. */
export const bandLabels: Record<HealthBand, [label: string, icon: Icon, color: string]> = {
  Healthy: ['Healthy, 80 or more', IconCircleCheck, 'var(--state-healthy)'],
  NeedsCare: ['Needs care, 50 to 79', IconAlertTriangle, 'var(--state-warning)'],
  Poor: ['Poor, below 50', IconCircleX, 'var(--state-critical)'],
  None: ['No score', IconMinus, 'var(--flow-todo)'],
};

export const bandOf = (score: number | null): HealthBand => (score === null ? 'None' : score >= 80 ? 'Healthy' : score >= 50 ? 'NeedsCare' : 'Poor');

export function BandLabel({ band }: { band: HealthBand }) {
  const [label, BandIcon, color] = bandLabels[band];
  return <Group gap={6} wrap="nowrap" c={color}><BandIcon size={16} aria-hidden /><Text size="sm" c={color}>{label}</Text></Group>;
}

const points = (value: number) => value.toLocaleString(undefined, { maximumFractionDigits: 1 });

/** The score in the repository list. A click shows how it was calculated, and lets Editors change the repository's role. */
export function HealthCell({ repository, health, canEdit }: { repository: Repository; health?: RepositoryHealth; canEdit: boolean }) {
  const [open, setOpen] = useState(false);
  if (!health) return <Text size="sm" c="dimmed">–</Text>;
  const [label, BandIcon, color] = bandLabels[bandOf(health.score)];
  return (
    <>
      <UnstyledButton onClick={() => setOpen(true)} aria-label={`Health of ${repository.name}: ${health.score ?? 'no score'}. Show the calculation`}>
        <Group gap={6} wrap="nowrap" c={color}>
          <BandIcon size={16} aria-hidden />
          <Text size="sm" fw={600} c={color}>{health.score ?? '–'}</Text>
          <Text size="xs" c="dimmed" td="underline">{label.split(',')[0]}{health.isIncomplete ? ', incomplete' : ''}</Text>
        </Group>
      </UnstyledButton>
      <Modal opened={open} onClose={() => setOpen(false)} title={`Health of ${repository.name}`} size="lg">
        <Calculation repository={repository} health={health} canEdit={canEdit} />
      </Modal>
    </>
  );
}

export function Calculation({ repository, health, canEdit }: { repository: Repository; health: RepositoryHealth; canEdit: boolean }) {
  const role = useChange((value: RepositoryRole | null) => unwrap(client.PUT('/api/repositories/{id}/role', { params: { path: { id: repository.id } }, body: { role: value } })), 'data');
  return (
    <Stack>
      {health.score !== null
        ? <Text>Score <b>{health.score}</b> = 100 × {points(health.earned)} points earned ÷ {number(health.possible)} points possible.</Text>
        : <Text>{health.noScore}</Text>}
      {health.isIncomplete && <Alert color="yellow">Some indicators have no data. They are left out rather than counted as failures, so the score is incomplete.</Alert>}
      {health.lines.length > 0 && (
        <Table>
          <Table.Thead><Table.Tr><Table.Th>Indicator</Table.Th><Table.Th>Result</Table.Th><Table.Th ta="right">Points</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>
            {health.lines.map((l) => {
              const [label, ResultIcon, color] = resultLabels[l.result];
              return (
                <Table.Tr key={l.indicator}>
                  <Table.Td>{indicatorLabels[l.indicator]}<Text size="xs" c="dimmed">{l.explanation}</Text></Table.Td>
                  <Table.Td><Group gap={6} wrap="nowrap" c={color}><ResultIcon size={16} aria-hidden /><Text size="sm" c={color}>{label}</Text></Group></Table.Td>
                  <Table.Td ta="right">{l.points === null ? '–' : `${points(l.points)} of ${l.weight}`}</Table.Td>
                </Table.Tr>
              );
            })}
          </Table.Tbody>
        </Table>
      )}
      <Text size="sm" c="dimmed">A commit or successful run gets full points within {health.warningMonths} months, half until {health.criticalMonths} months, and none after that.</Text>
      <Group align="end">
        {canEdit ? (
          <NativeSelect label="Kind of repository" value={health.role} disabled={role.isPending}
            data={Object.entries(roleLabels).map(([value, label]) => ({ value, label }))} onChange={(e) => role.mutate(e.currentTarget.value as RepositoryRole)} />
        ) : <Text size="sm">Kind of repository: {roleLabels[health.role]}</Text>}
        {health.roleSetByHand
          ? <Group gap="xs"><Badge variant="light" color="gray">Set by hand</Badge>{canEdit && <Button size="compact-sm" variant="default" onClick={() => role.mutate(null)}>Use the suggestion</Button>}</Group>
          : <Text size="xs" c="dimmed">Suggested from what GitHub shows</Text>}
      </Group>
      {role.error && <ErrorMessage error={role.error} />}
    </Stack>
  );
}

/** Weights per kind of repository, for all organisations or one organisation. */
export function HealthWeightsSection({ organisationId, projectLevel }: { organisationId?: number; projectLevel: boolean }) {
  const weights = useQuery({ queryKey: ['data', 'health-weights', organisationId ?? null], enabled: !projectLevel,
    queryFn: () => unwrap(client.GET('/api/repository-health/weights', { params: { query: { organisationId } } })) });
  const set = useChange((body: { role: RepositoryRole; indicator: HealthIndicator; weight: number | null; isEnabled: boolean | null }) =>
    unwrap(client.PUT('/api/repository-health/weights', { body: { organisationId: organisationId ?? null, ...body } })), 'data');
  return (
    <Card withBorder component="section" aria-labelledby="health-title">
      <Title order={2} size="h4" id="health-title"><Group gap="xs"><IconHeartbeat size={18} aria-hidden />Repository health weights</Group></Title>
      <Text size="sm" c="dimmed" mb="sm">Score = 100 × weights of indicators met ÷ weights of indicators that apply. Planning repositories get no score. An organisation uses its own weight, then the one for all organisations, then the starting weight.</Text>
      {projectLevel ? <Text size="sm">Health weights are set for all organisations or per organisation. Choose one of those levels.</Text> : (
        <Loaded query={weights}>
          {(view) => (
            <>
              {!view.canEdit && <Text size="sm" c="dimmed" mb="xs">{view.organisationId === null
                ? 'Only administrators change the weights for all organisations, because they also apply to organisations others cannot see.'
                : 'Changing this organisation\'s weights needs access to its private data, because they also apply to its private repositories.'}</Text>}
              {set.error && <ErrorMessage error={set.error} />}
              <Table.ScrollContainer minWidth={640}>
                <Table>
                  <Table.Thead><Table.Tr><Table.Th>Kind</Table.Th><Table.Th>Indicator</Table.Th><Table.Th>Weight</Table.Th><Table.Th>Counts</Table.Th><Table.Th>Source</Table.Th></Table.Tr></Table.Thead>
                  <Table.Tbody>
                    {view.weights.map((w) => {
                      const applies = w.own ?? w.inherited;
                      const label = `${roleLabels[w.role]}: ${indicatorLabels[w.indicator]}`;
                      const save = (weight: number, isEnabled: boolean) => set.mutate({ role: w.role, indicator: w.indicator, weight, isEnabled });
                      return (
                        <Table.Tr key={`${w.role}-${w.indicator}`}>
                          <Table.Td>{roleLabels[w.role]}</Table.Td>
                          <Table.Td>{indicatorLabels[w.indicator]}</Table.Td>
                          <Table.Td>{view.canEdit
                            ? <NumberInput aria-label={`Weight of ${label}`} size="xs" w={80} min={0} max={100} allowDecimal={false} defaultValue={applies.weight} key={applies.weight}
                              onBlur={(e) => { const value = Number(e.currentTarget.value); if (Number.isInteger(value) && value !== applies.weight) save(value, applies.isEnabled); }} />
                            : number(applies.weight)}</Table.Td>
                          <Table.Td>{view.canEdit
                            ? <Switch aria-label={`${label} counts`} checked={applies.isEnabled} onChange={(e) => save(applies.weight, e.currentTarget.checked)} />
                            : applies.isEnabled ? 'Yes' : 'Switched off'}</Table.Td>
                          <Table.Td>{w.own
                            ? <Group gap="xs" wrap="nowrap"><Text size="sm">This level</Text>{view.canEdit && <Button size="compact-xs" variant="default" onClick={() => set.mutate({ role: w.role, indicator: w.indicator, weight: null, isEnabled: null })}>Restore</Button>}</Group>
                            : <Text size="sm" c="dimmed">{view.organisationId === null ? 'Starting weight' : 'Inherited'}</Text>}</Table.Td>
                        </Table.Tr>
                      );
                    })}
                  </Table.Tbody>
                </Table>
              </Table.ScrollContainer>
            </>
          )}
        </Loaded>
      )}
    </Card>
  );
}
