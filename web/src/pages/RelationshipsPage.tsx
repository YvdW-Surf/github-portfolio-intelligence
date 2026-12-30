import { Alert, Anchor, Badge, Button, Card, Checkbox, Group, SegmentedControl, Stack, Text, TextInput, Title } from '@mantine/core';
import { IconTopologyStar3 } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { client, unwrap, useChange, useProjects, useRelationships, useRepositories, type Project, type Relationship, type Repository } from '../api';
import { around, arrange, edgeOf, isOwn, rowHeight, type Edge, type NodeKey, type Selection } from '../relationshipMap';
import { DataTable, type Column } from '../table';
import { Empty, ErrorMessage, Loaded, Page, number, plural } from '../ui';
import { ViewsMenu } from '../views';
import { Choice, FilterBar, useFilters } from './DataPages';

const stateColors = { Confirmed: 'green', Inferred: 'yellow', Rejected: 'gray' } as const;
const stateLabels = { Confirmed: 'Confirmed', Inferred: 'Suggested', Rejected: 'Rejected' } as const;
const conflict = 'Rejected here, but GitHub still shows it';

function evidence(r: Relationship) {
  return [r.isLinked && 'linked on GitHub', r.itemCount > 0 && plural(r.itemCount, 'card'), r.inferredReferences > 0 && plural(r.inferredReferences, 'reference'),
    r.decision === 'Added' && 'added by hand', r.decision === 'Confirmed' && 'confirmed by hand', r.decision === 'Rejected' && 'rejected by hand'].filter(Boolean).join(', ');
}

const useDecide = () => useChange(({ projectId, repositoryId, decision }: Pick<Relationship, 'projectId' | 'repositoryId' | 'decision'>) =>
  unwrap(client.PUT('/api/relationships/{projectId}/{repositoryId}', { params: { path: { projectId, repositoryId } }, body: { decision } })), 'data');
type Decide = ReturnType<typeof useDecide>;

function Decision({ relationship: r, decide }: { relationship: Relationship; decide: Decide }) {
  const name = `${r.projectTitle} and ${r.repositoryName}`;
  const change = (decision: Relationship['decision']) => decide.mutate({ projectId: r.projectId, repositoryId: r.repositoryId, decision });
  return (
    <Group gap="xs" wrap="nowrap">
      {r.decision === 'None'
        ? <>
            {r.state === 'Inferred' && <Button size="compact-sm" variant="light" aria-label={`Confirm ${name}`} onClick={() => change('Confirmed')}>Confirm</Button>}
            <Button size="compact-sm" variant="default" aria-label={`Reject ${name}`} onClick={() => change('Rejected')}>Reject</Button>
          </>
        : <Button size="compact-sm" variant="default" aria-label={`Undo the decision on ${name}`} onClick={() => change('None')}>Undo</Button>}
    </Group>
  );
}

/** What the map keeps in the address. Anything else, such as a sorted column in a saved view from before the map, belongs to the table. */
const mapKeys = ['view', 'q', 'project', 'repository', 'hide', 'closed'];

export function RelationshipsPage({ canEdit }: { canEdit: boolean }) {
  const [params, setParams] = useSearchParams();
  const asked = params.get('view');
  const isTable = asked === 'table' || (asked === null && [...params.keys()].some((k) => !mapKeys.includes(k)));
  const show = (view: string) => setParams((old) => {
    // The search and the chosen board or repository mean the same in both views.
    const next = new URLSearchParams([...old].filter(([k]) => ['q', 'project', 'repository'].includes(k)));
    if (view === 'table') next.set('view', view);
    return next;
  });
  return (
    <Page title="Relationships" actions={<><SegmentedControl aria-label="View" size="xs" value={isTable ? 'table' : 'map'} onChange={show} data={[{ value: 'map', label: 'Map' }, { value: 'table', label: 'Table' }]} /><ViewsMenu /></>}
      description="Which repositories belong to which projects. References between issues only suggest a relationship; a person confirms it.">
      {isTable ? <RelationshipTable canEdit={canEdit} /> : <RelationshipMap canEdit={canEdit} />}
    </Page>
  );
}

const nothing = <Empty icon={IconTopologyStar3} title="No relationships found">They appear when boards contain issues from repositories, or when repositories are linked to a project.</Empty>;

type MapNode = { key: NodeKey; label: string; project?: Project; repository?: Repository };

/** The address of a board or repository on the map. */
function address(params: URLSearchParams, selection: Selection) {
  const next = new URLSearchParams(params);
  for (const key of ['q', 'project', 'repository']) next.delete(key);
  if (selection.board) next.set('project', selection.board.slice(1));
  if (selection.repository) next.set('repository', selection.repository.slice(1));
  return `?${next}`;
}
const only = (key: NodeKey): Selection => (key.startsWith('b') ? { board: key } : { repository: key });

function RelationshipMap({ canEdit }: { canEdit: boolean }) {
  const query = useRelationships();
  const projects = useProjects();
  const repositories = useRepositories();
  const nodes = useMemo(() => {
    const result = new Map<NodeKey, MapNode>();
    const count = (values: string[]) => values.reduce((m, v) => m.set(v, (m.get(v) ?? 0) + 1), new Map<string, number>());
    const titles = count((projects.data ?? []).map((p) => p.title)), names = count((repositories.data ?? []).map((r) => r.name));
    for (const p of projects.data ?? []) result.set(`b${p.id}`, { key: `b${p.id}`, label: titles.get(p.title)! > 1 ? `${p.title} #${p.number}` : p.title, project: p });
    for (const r of repositories.data ?? []) result.set(`r${r.id}`, { key: `r${r.id}`, label: names.get(r.name)! > 1 ? `${r.organisation}/${r.name}` : r.name, repository: r });
    // A repository that is hidden because its relationship was rejected is known by that relationship only.
    for (const x of query.data ?? []) {
      if (!result.has(`b${x.projectId}`)) result.set(`b${x.projectId}`, { key: `b${x.projectId}`, label: x.projectTitle });
      if (!result.has(`r${x.repositoryId}`)) result.set(`r${x.repositoryId}`, { key: `r${x.repositoryId}`, label: x.repositoryName });
    }
    return result;
  }, [projects.data, repositories.data, query.data]);
  return <Loaded query={query}>{(all) => (all.length === 0 && !canEdit ? nothing : <MapView all={all} nodes={nodes} canEdit={canEdit} isComplete={projects.data !== undefined && repositories.data !== undefined} />)}</Loaded>;
}

function MapView({ all, nodes, canEdit, isComplete }: { all: Relationship[]; nodes: Map<NodeKey, MapNode>; canEdit: boolean; isComplete: boolean }) {
  const [params, setParams] = useSearchParams();
  const navigate = useNavigate();
  const decide = useDecide();
  const top = useRef<HTMLDivElement>(null);
  const [hover, setHover] = useState<Selection>({});
  const id = (name: string) => { const value = Number(params.get(name)); return Number.isInteger(value) && value > 0 ? value : null; };
  const [project, repository] = [id('project'), id('repository')];
  const selection: Selection = { board: project ? `b${project}` : undefined, repository: repository ? `r${repository}` : undefined };
  const isSelected = !!(selection.board || selection.repository);
  const q = isSelected ? '' : params.get('q') ?? '';
  const hidden = (params.get('hide') ?? '').split(',');
  const closed = params.get('closed') === '1';
  const change = (edit: (next: URLSearchParams) => void) => setParams((old) => { const next = new URLSearchParams(old); edit(next); return next; }, { replace: true });
  const toggle = (state: string, shown: boolean) => change((p) => { const next = ['Confirmed', 'Inferred'].filter((s) => (s === state ? !shown : hidden.includes(s))); if (next.length > 0) p.set('hide', next.join(',')); else p.delete('hide'); });
  const everything = address(params, {});

  const base = all.map(edgeOf).filter((e) => e.relationship.state !== 'Rejected' && (closed || !nodes.get(e.board)?.project?.isClosed || e.board === selection.board));
  const pool = base.filter((e) => !hidden.includes(e.relationship.state));
  const words = q.toLowerCase().split(/\s+/).filter(Boolean);
  const matches = (key: NodeKey) => {
    const n = nodes.get(key)!, text = [n.label, n.project?.description, n.repository?.description, n.repository?.language, ...(n.repository?.topics ?? [])].join(' ').toLowerCase();
    return words.every((w) => text.includes(w));
  };
  const edges = around(words.length > 0 ? pool.filter((e) => matches(e.board) || matches(e.repository)) : pool, selection);
  const signature = edges.map((e) => `${e.board}-${e.repository}`).join();
  // The order depends only on which lines there are. Pointing at one must not calculate it again.
  const layout = useMemo(() => arrange(edges), [signature]);
  const degree = new Map<NodeKey, number>();
  for (const e of pool) for (const k of [e.board, e.repository]) degree.set(k, (degree.get(k) ?? 0) + 1);

  const marked = isSelected ? selection : hover;
  const isMarked = !!(marked.board || marked.repository);
  const near = new Set(edges.filter((e) => isOwn(e, marked)).flatMap((e) => [e.board, e.repository]));
  const total = (state: string) => number(base.filter((e) => e.relationship.state === state).length);

  useEffect(() => {
    // The map gets shorter after a click far down. The header of the application covers the top 56 pixels.
    if (isSelected && window.scrollY > 0 && (top.current?.getBoundingClientRect().top ?? 56) < 56) top.current?.scrollIntoView();
  }, [project, repository, isSelected]);
  useEffect(() => {
    const leave = (e: KeyboardEvent) => { if (e.key === 'Escape' && isSelected && !document.querySelector('[role=dialog], [role=menu]')) void navigate(everything); };
    window.addEventListener('keydown', leave);
    return () => window.removeEventListener('keydown', leave);
  }, [isSelected, everything, navigate]);

  const node = (key: NodeKey) => {
    const n = nodes.get(key)!, isCurrent = key === selection.board || key === selection.repository, count = degree.get(key) ?? 0;
    const tags = tagsOf(n);
    return (
      <Link key={key} className={`map-node ${key.startsWith('b') ? 'map-board' : 'map-repository'}`} style={{ top: layout.y.get(key) }} data-faded={(isMarked && !near.has(key) && !isCurrent) || undefined} aria-current={isCurrent || undefined}
        to={isCurrent ? everything : address(params, only(key))} title={n.label} aria-label={[n.label, ...tags, plural(count, 'relationship')].join(', ')}
        onMouseEnter={() => setHover(only(key))} onMouseLeave={() => setHover({})}>
        <span className="map-label">{n.label}</span>{tags.map((t) => <span key={t} className="map-tag">{t}</span>)}<span className="map-count">{number(count)}</span>
      </Link>
    );
  };
  return (
    <>
      {decide.error && <ErrorMessage error={decide.error} />}
      <Group ref={top} align="center" gap="lg" className="map-top">
        <TextInput type="search" aria-label="Find a board or repository" placeholder="Find a board or repository" w={260} value={q}
          onChange={(e) => { const { value } = e.currentTarget; change((p) => { p.delete('project'); p.delete('repository'); if (value) p.set('q', value); else p.delete('q'); }); }} />
        <Checkbox checked={!hidden.includes('Confirmed')} onChange={(e) => toggle('Confirmed', e.currentTarget.checked)} label={<><span className="map-key" aria-hidden /> Confirmed ({total('Confirmed')})</>} />
        <Checkbox checked={!hidden.includes('Inferred')} onChange={(e) => toggle('Inferred', e.currentTarget.checked)} label={<><span className="map-key" data-suggested aria-hidden /> Suggested ({total('Inferred')})</>} />
        <Checkbox checked={closed} onChange={(e) => { const { checked } = e.currentTarget; change((p) => (checked ? p.set('closed', '1') : p.delete('closed'))); }} label="Closed boards" />
        {(isSelected || q) && <Button component={Link} to={everything} variant="default" size="compact-md">Show everything</Button>}
      </Group>
      <div className="map-grid">
        <section aria-label="Map">
          {edges.length === 0 ? <Empty icon={IconTopologyStar3} title="Nothing to show on the map">{isSelected ? 'This selection has no relationship that matches the choices above.' : 'Change the search or the choices above.'}</Empty> : <>
            <div className="map-heads"><Text fw={600}>Boards ({number(layout.boards.length)})</Text><Text fw={600}>Repositories ({number(layout.repositories.length)})</Text></div>
            <div className="map" style={{ height: layout.height }}>
              {/* The panel gives the same evidence in words, so the lines are for the mouse only. */}
              <svg viewBox={`0 0 100 ${layout.height}`} preserveAspectRatio="none" aria-hidden>
                {edges.map((e) => {
                  const r = e.relationship, a = layout.y.get(e.board)! + rowHeight / 2 - 2, b = layout.y.get(e.repository)! + rowHeight / 2 - 2, d = `M0 ${a}C50 ${a} 50 ${b} 100 ${b}`, own = isOwn(e, marked);
                  const suggested = r.state === 'Inferred';
                  return (
                    <g key={`${e.board}${e.repository}`} onMouseEnter={() => setHover({ board: e.board, repository: e.repository })} onMouseLeave={() => setHover({})} onClick={() => void navigate(address(params, { board: e.board, repository: e.repository }))}>
                      <path className="map-line" d={d} data-suggested={suggested || undefined} data-own={own || undefined} data-faded={(isMarked && !own) || undefined} strokeWidth={suggested ? 1.5 : Math.min(6, 1.5 + Math.log10(1 + r.itemCount) * 1.5)} />
                      <path className="map-hit" d={d}><title>{`${nodes.get(e.board)!.label} and ${nodes.get(e.repository)!.label}: ${evidence(r)}`}</title></path>
                    </g>
                  );
                })}
              </svg>
              {layout.boards.map(node)}
              {layout.repositories.map(node)}
            </div>
          </>}
          {isComplete && !isSelected && !q && <Outside all={all} nodes={nodes} />}
        </section>
        <Card withBorder component="section" className="map-panel" aria-label="Details">
          {selection.board && selection.repository ? <Pair all={all} board={nodes.get(selection.board)} repository={nodes.get(selection.repository)} params={params} decide={decide} canEdit={canEdit} isComplete={isComplete} />
            : isSelected ? <Details node={nodes.get((selection.board ?? selection.repository)!)} all={all} nodes={nodes} params={params} decide={decide} canEdit={canEdit} isComplete={isComplete} />
            : <Start edges={pool} rejected={all.filter((r) => r.state === 'Rejected').length} nodes={nodes} params={params} />}
        </Card>
      </div>
    </>
  );
}

const tagsOf = (n: MapNode) => [(n.project ?? n.repository)?.isPrivate && 'private', n.project?.isClosed && 'closed', n.repository?.isArchived && 'archived', (n.project ?? n.repository)?.missingSince && 'not found'].filter((t) => typeof t === 'string');

function Outside({ all, nodes }: { all: Relationship[]; nodes: Map<NodeKey, MapNode> }) {
  const known = new Set(all.filter((r) => r.state !== 'Rejected').map(edgeOf).flatMap((e) => [e.board, e.repository]));
  const lone = [...nodes.values()].filter((n) => !known.has(n.key) && !(n.project ?? n.repository)?.missingSince);
  const boards = lone.filter((n) => n.project).length, repositories = lone.length - boards;
  return lone.length === 0 ? null : <Text size="sm" c="dimmed" mt="md">Not on the map: {plural(boards, 'board')} and {plural(repositories, 'repository', 'repositories')} without any known relationship.</Text>;
}

const Entry = ({ to, label, children }: { to: string; label: string; children: ReactNode }) => <div className="map-entry"><Anchor component={Link} to={to}>{label}</Anchor>{children}</div>;
const Heading = ({ children }: { children: ReactNode }) => <Title order={3} size="h6" mt="md" mb={4}>{children}</Title>;

function Start({ edges, rejected, nodes, params }: { edges: Edge[]; rejected: number; nodes: Map<NodeKey, MapNode>; params: URLSearchParams }) {
  const top = (side: 'board' | 'repository', state: Relationship['state']) => {
    const counts = new Map<NodeKey, number>();
    for (const e of edges) if (e.relationship.state === state) counts.set(e[side], (counts.get(e[side]) ?? 0) + 1);
    return [...counts].filter(([, n]) => n > 1).sort((a, b) => b[1] - a[1] || nodes.get(a[0])!.label.localeCompare(nodes.get(b[0])!.label)).slice(0, 5);
  };
  const [shared, open] = [top('repository', 'Confirmed'), top('board', 'Inferred')];
  return (
    <>
      <Title order={2} size="h4">Where to start</Title>
      <Text size="sm" c="dimmed">Select a board, a repository or a line. A solid line is confirmed, and thicker with more cards. A dashed line is a suggestion.</Text>
      {shared.length > 0 && <Heading>Repositories on the most boards</Heading>}
      {shared.map(([key, n]) => <Entry key={key} to={address(params, only(key))} label={nodes.get(key)!.label}><Text size="xs" c="dimmed">on {plural(n, 'board')}</Text></Entry>)}
      {open.length > 0 && <Heading>Boards with open suggestions</Heading>}
      {open.map(([key, n]) => <Entry key={key} to={address(params, only(key))} label={nodes.get(key)!.label}><Text size="xs" c="dimmed">{plural(n, 'suggestion')} to decide</Text></Entry>)}
      {rejected > 0 && <Text size="sm" mt="md"><Anchor component={Link} to="?view=table&state=Rejected">{plural(rejected, 'rejected relationship')}</Anchor> not on the map.</Text>}
    </>
  );
}

function Details({ node, all, nodes, params, decide, canEdit, isComplete }: { node: MapNode | undefined; all: Relationship[]; nodes: Map<NodeKey, MapNode>; params: URLSearchParams; decide: Decide; canEdit: boolean; isComplete: boolean }) {
  const shared = useQuery({ queryKey: ['data', 'shared-cards'], queryFn: () => unwrap(client.GET('/api/relationships/shared-cards')) });
  if (!node) return isComplete ? <Text size="sm">It does not exist, or you may not see it.</Text> : null;
  const { project, repository } = node, isBoard = node.key.startsWith('b'), id = Number(node.key.slice(1));
  const own = all.filter((r) => (isBoard ? r.projectId : r.repositoryId) === id).sort((a, b) => b.itemCount - a.itemCount || b.inferredReferences - a.inferredReferences);
  const others = isBoard ? 'repositories' : 'boards', url = (project ?? repository)?.url;
  const same = isBoard ? (shared.data ?? []).filter((s) => s.projectId === id || s.otherProjectId === id).map((s) => ({ key: `b${s.projectId === id ? s.otherProjectId : s.projectId}` as NodeKey, cards: s.cards })).filter((s) => nodes.has(s.key)) : [];
  return (
    <>
      <Title order={2} size="h4" className="map-title">{node.label}</Title>
      <Text size="xs" c="dimmed">{[isBoard ? 'Board' : 'Repository', ...tagsOf(node), repository?.language, repository && plural(repository.openIssues, 'open issue')].filter(Boolean).join(' · ')}</Text>
      {url && <Group gap="sm" mt={4}><Anchor size="sm" component={Link} to={`/${isBoard ? 'projects' : 'repositories'}/${id}`}>Details</Anchor><Anchor size="sm" href={url} target="_blank" rel="noreferrer">GitHub</Anchor></Group>}
      {own.length === 0 && <Text size="sm" mt="md">No known relationships.{canEdit && ' You can add one in the table.'}</Text>}
      {(['Inferred', 'Confirmed', 'Rejected'] as const).map((state) => {
        const list = own.filter((r) => r.state === state);
        return list.length === 0 ? null : (
          <div key={state}>
            <Heading>{stateLabels[state]} {others} ({number(list.length)})</Heading>
            {state === 'Inferred' && <Text size="xs" c="dimmed" mb={4}>Issues refer to each other. That alone does not prove that they belong together.</Text>}
            {list.map((r) => {
              const key: NodeKey = isBoard ? `r${r.repositoryId}` : `b${r.projectId}`;
              return (
                <Entry key={key} to={address(params, only(key))} label={nodes.get(key)!.label}>
                  <Text size="xs" c="dimmed">{evidence(r)}</Text>
                  {r.hasConflict && <Text size="xs" c="var(--state-warning)">{conflict}</Text>}
                  {canEdit && (r.state === 'Inferred' || r.decision !== 'None') && <Decision relationship={r} decide={decide} />}
                </Entry>
              );
            })}
          </div>
        );
      })}
      {same.length > 0 && <Heading>Boards with the same cards ({number(same.length)})</Heading>}
      {same.map((s) => <Entry key={s.key} to={address(params, only(s.key))} label={nodes.get(s.key)!.label}><Text size="xs" c="dimmed">{plural(s.cards, 'card')} on both</Text></Entry>)}
    </>
  );
}

/** One line: a board and a repository. */
function Pair({ all, board, repository, params, decide, canEdit, isComplete }: { all: Relationship[]; board: MapNode | undefined; repository: MapNode | undefined; params: URLSearchParams; decide: Decide; canEdit: boolean; isComplete: boolean }) {
  if (!board || !repository) return isComplete ? <Text size="sm">It does not exist, or you may not see it.</Text> : null;
  const [projectId, repositoryId] = [Number(board.key.slice(1)), Number(repository.key.slice(1))];
  const r = all.find((x) => x.projectId === projectId && x.repositoryId === repositoryId);
  return (
    <Stack gap="xs">
      {r ? <Badge variant="light" color={stateColors[r.state]}>{stateLabels[r.state]}</Badge> : <Badge variant="light" color="gray">Not related</Badge>}
      <Title order={2} size="h4" className="map-title">{board.label} and {repository.label}</Title>
      {r && <Text size="sm">Why: {evidence(r)}.</Text>}
      {r?.hasConflict && <Alert color="yellow">{conflict}.</Alert>}
      {r?.state === 'Inferred' && <Text size="sm" c="dimmed">References alone do not prove that a repository belongs to a board. A person decides.</Text>}
      {canEdit && (r ? <Decision relationship={r} decide={decide} /> : <Button size="compact-sm" loading={decide.isPending} onClick={() => decide.mutate({ projectId, repositoryId, decision: 'Added' })}>Add this relationship</Button>)}
      <Entry to={address(params, only(board.key))} label={`Everything on ${board.label}`}>{null}</Entry>
      <Entry to={address(params, only(repository.key))} label={`Everything on ${repository.label}`}>{null}</Entry>
    </Stack>
  );
}

function RelationshipTable({ canEdit }: { canEdit: boolean }) {
  const query = useRelationships();
  const projects = useProjects();
  const repositories = useRepositories();
  const filters = useFilters();
  const decide = useDecide();
  const { projectId, repositoryId } = { projectId: Number(filters.get('project')), repositoryId: Number(filters.get('repository')) };
  return (
    <>
      {decide.error && <ErrorMessage error={decide.error} />}
      <Loaded query={query}>
        {(all) => {
          const rows = all.filter((r) => (!projectId || r.projectId === projectId) && (!repositoryId || r.repositoryId === repositoryId));
          const projectOf = new Map((projects.data ?? []).map((p) => [p.id, p]));
          const repositoryOf = new Map((repositories.data ?? []).map((r) => [r.id, r]));
          const columns: Column<Relationship>[] = [
            { key: 'projectName', label: 'Project', sort: (r) => r.projectTitle, filter: { type: 'text', text: (r) => [r.projectTitle] }, cell: (r) => r.projectTitle },
            { key: 'repositoryName', label: 'Repository', sort: (r) => r.repositoryName, filter: { type: 'text', text: (r) => [r.repositoryName] }, cell: (r) => r.repositoryName },
            { key: 'state', label: 'State', sort: (r) => r.state, filter: { type: 'choice', values: (r) => [r.state], options: Object.entries(stateLabels).map(([value, label]) => ({ value, label })) }, cell: (r) => <Badge variant="light" color={stateColors[r.state]} miw="max-content">{stateLabels[r.state]}</Badge> },
            { key: 'why', label: 'Why', sort: evidence, filter: { type: 'text', text: (r) => [evidence(r), r.hasConflict ? conflict : null] }, cell: (r) => <>{evidence(r)}{r.hasConflict && <Text size="xs" c="var(--state-warning)">{conflict}</Text>}</> },
            ...(canEdit ? [{ key: 'decision', label: 'Decision', cell: (r: Relationship) => <Decision relationship={r} decide={decide} /> }] : []),
          ];
          const canAdd = canEdit && projectId > 0 && repositoryId > 0 && !all.some((r) => r.projectId === projectId && r.repositoryId === repositoryId);
          return (
            <>
              <FilterBar filters={filters}>
                <Choice filters={filters} name="project" label="Project" all="All projects" options={(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.title} (${p.organisation} #${p.number})` }))} />
                <Choice filters={filters} name="repository" label="Repository" all="All repositories" options={(repositories.data ?? []).map((r) => ({ value: String(r.id), label: `${r.organisation}/${r.name}` }))} />
                {canAdd && <Button loading={decide.isPending} onClick={() => decide.mutate({ projectId, repositoryId, decision: 'Added' })}>Add this relationship</Button>}
              </FilterBar>
              {canEdit && <Text size="sm" c="dimmed">To add a relationship, choose a project and a repository that are not related yet.</Text>}
              {all.length === 0
                ? <Empty icon={IconTopologyStar3} title="No relationships found">They appear when boards contain issues from repositories, or when repositories are linked to a project.</Empty>
                : <DataTable columns={columns} rows={rows} rowKey={(r) => `${r.projectId}-${r.repositoryId}`} state={filters.state} minWidth={760} clears={['q', 'project', 'repository']} count={{ total: all.length, one: 'relationship' }}
                    search={(r) => { const p = projectOf.get(r.projectId), x = repositoryOf.get(r.repositoryId); return [r.projectTitle, r.repositoryName, stateLabels[r.state], evidence(r), r.hasConflict ? conflict : null,
                      p?.organisation, p?.description, p && `#${p.number}`, x?.organisation, x?.description, x?.language, ...(x?.topics ?? [])]; }}
                    exported={{ name: 'relationships', columns: [['Project', (r) => r.projectTitle], ['Repository', (r) => r.repositoryName], ['State', (r) => stateLabels[r.state]], ['Why', evidence]] }} />}
            </>
          );
        }}
      </Loaded>
    </>
  );
}
