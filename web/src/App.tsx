import { ActionIcon, Alert, AppShell, Badge, Box, Burger, Button, Card, Center, Group, Loader, Menu, NavLink, Stack, Text, Title, useMantineColorScheme } from '@mantine/core';
import { useDisclosure } from '@mantine/hooks';
import {
  IconBrandGithub, IconBuilding, IconChartLine, IconClipboardList, IconDeviceDesktop, IconFolders, IconGitFork, IconHistory, IconLayoutDashboard,
  IconAdjustments, IconArrowsExchange, IconBinaryTree, IconTimeline, IconLinkPlus, IconListCheck, IconLogout, IconMoon, IconRun, IconSettings, IconSun, IconTopologyStar3, IconUsers, type Icon,
} from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { Link, Navigate, Route, Routes, useLocation, useSearchParams } from 'react-router';
import { client, unwrap, useSession, type Session } from './api';
import { SyncBar } from './SyncBar';
import { AuditPage } from './pages/AuditPage';
import { ConfigurationPage, FlowItemsPage, FlowPage } from './pages/FlowPages';
import { ProjectsPage, ReportPage, RepositoriesPage } from './pages/DataPages';
import { RelationshipsPage } from './pages/RelationshipsPage';
import { PortfolioPage } from './pages/Dashboard';
import { ProjectPage, RepositoryPage, WorkItemPage } from './pages/DetailPages';
import { ChangesPage } from './pages/ChangesPage';
import { QualityPage } from './pages/QualityPage';
import { SprintsPage } from './pages/SprintsPage';
import { MissingLinksPage } from './pages/MissingLinksPage';
import { OrganisationsPage } from './pages/OrganisationsPage';
import { SettingsPage } from './pages/SettingsPage';
import { TicketsPage } from './pages/TicketsPage';
import { TimelinePage } from './pages/TimelinePage';
import { UsersPage } from './pages/UsersPage';
import { Empty, ErrorMessage, Loaded, Page } from './ui';

type SignedIn = NonNullable<Session['user']>;

const main = [
  { path: '/', label: 'Portfolio', icon: IconLayoutDashboard, page: () => <PortfolioPage /> },
  { path: '/changes', label: 'What changed', icon: IconArrowsExchange, page: () => <ChangesPage /> },
  { path: '/projects', label: 'Projects', icon: IconFolders, page: () => <ProjectsPage /> },
  { path: '/repositories', label: 'Repositories', icon: IconGitFork, page: (canEdit: boolean) => <RepositoriesPage canEdit={canEdit} /> },
  { path: '/flow', label: 'Flow analytics', icon: IconChartLine, page: (canEdit: boolean) => <FlowPage canEdit={canEdit} /> },
  { path: '/sprints', label: 'Sprint report', icon: IconRun, page: () => <SprintsPage /> },
  { path: '/data-quality', label: 'Data quality', icon: IconListCheck, page: () => <QualityPage /> },
  { path: '/relationships', label: 'Relationships', icon: IconTopologyStar3, page: (canEdit: boolean) => <RelationshipsPage canEdit={canEdit} /> },
  { path: '/tickets', label: 'Ticket tree', icon: IconBinaryTree, page: () => <TicketsPage /> },
  { path: '/timeline', label: 'Ticket timeline', icon: IconTimeline, page: () => <TimelinePage /> },
  { path: '/missing-links', label: 'Missing links', icon: IconLinkPlus, page: (canEdit: boolean) => <MissingLinksPage canEdit={canEdit} /> },
  { path: '/report', label: 'Discovery report', icon: IconClipboardList, page: () => <ReportPage /> },
];
/** Pages without a menu entry: reached from a figure. */
const hidden = [
  { path: '/flow/items', label: 'Flow analytics', icon: IconChartLine, page: () => <FlowItemsPage /> },
  { path: '/projects/:id', label: 'Projects', icon: IconFolders, page: () => <ProjectPage /> },
  { path: '/repositories/:id', label: 'Repositories', icon: IconGitFork, page: (canEdit: boolean) => <RepositoryPage canEdit={canEdit} /> },
  { path: '/items/:id', label: 'Work item', icon: IconChartLine, page: () => <WorkItemPage /> },
];
const editing = [{ path: '/configuration', label: 'Configuration', icon: IconAdjustments, page: () => <ConfigurationPage /> }];
const administration = [
  { path: '/admin/users', label: 'Users', icon: IconUsers, page: <UsersPage /> },
  { path: '/admin/organisations', label: 'Organisations', icon: IconBuilding, page: <OrganisationsPage /> },
  { path: '/admin/settings', label: 'Settings', icon: IconSettings, page: <SettingsPage /> },
  { path: '/admin/audit', label: 'Audit log', icon: IconHistory, page: <AuditPage /> },
];

export function App() {
  const session = useSession();
  if (session.error && !session.data) return <Center h="100vh" p="md"><ErrorMessage error={session.error} retry={() => void session.refetch()} /></Center>;
  if (!session.data) return <Center h="100vh"><Loader aria-label="Loading" /></Center>;
  return session.data.user ? <Frame user={session.data.user} /> : <SignIn configured={session.data.signInConfigured} />;
}

const reasons: Record<string, string> = {
  denied: 'This GitHub account has no access. Ask an administrator to add your GitHub username.',
  failed: 'Signing in did not work. Please try again.',
};

function SignIn({ configured }: { configured: boolean }) {
  const reason = reasons[useSearchParams()[0].get('signin') ?? ''];
  return (
    <Center component="main" mih="100vh" p="md">
      <Card withBorder w={420} maw="100%" p="xl" radius="md">
        <Stack>
          <Title order={1} size="h3">GitHub Portfolio &amp; Flow Intelligence</Title>
          <Text c="dimmed">See how work flows across your GitHub organisations.</Text>
          {reason && <Alert color="yellow">{reason}</Alert>}
          {configured
            ? <Button component="a" href="/auth/login" leftSection={<IconBrandGithub aria-hidden />} size="md">Sign in with GitHub</Button>
            : <Alert color="yellow" title="Sign-in is not set up yet">Add the GitHub OAuth settings and restart the application. The steps are in docs/AUTHENTICATION.md.</Alert>}
        </Stack>
      </Card>
    </Center>
  );
}

function Frame({ user }: { user: SignedIn }) {
  const [opened, { toggle, close }] = useDisclosure();
  const { pathname } = useLocation();
  const isAdministrator = user.role === 'Administrator';
  const canEdit = user.role !== 'Viewer';
  const link = ({ path, label, icon: LinkIcon }: { path: string; label: string; icon: Icon }) => (
    <NavLink key={path} component={Link} to={path} label={label} leftSection={<LinkIcon size={18} aria-hidden />} active={pathname === path}
      aria-current={pathname === path ? 'page' : undefined} onClick={close} />
  );
  return (
    <AppShell header={{ height: 56 }} navbar={{ width: 230, breakpoint: 'sm', collapsed: { mobile: !opened } }} padding="lg">
      <AppShell.Header>
        <Group h="100%" px="md" justify="space-between" wrap="nowrap">
          <Group gap="sm" wrap="nowrap">
            <Burger opened={opened} onClick={toggle} hiddenFrom="sm" size="sm" aria-label="Menu" aria-expanded={opened} />
            <Text fw={700} truncate>Portfolio &amp; Flow</Text>
          </Group>
          <Group gap="xs" wrap="nowrap"><ThemeMenu /><AccountMenu user={user} /></Group>
        </Group>
      </AppShell.Header>
      <AppShell.Navbar p="xs" aria-label="Main" style={{ overflowY: 'auto' }}>
        {main.map(link)}
        {canEdit && editing.map(link)}
        {isAdministrator && <><Text size="xs" c="dimmed" fw={600} mt="md" mb={4} px="sm">Administration</Text>{administration.map(link)}</>}
      </AppShell.Navbar>
      <AppShell.Main>
        <Box maw={1200} mx="auto">
          <SyncBar canStart={canEdit} />
          <Routes>
            {[...main, ...hidden, ...(canEdit ? editing : [])].map((m) => <Route key={m.path} path={m.path} element={<WithAccess {...m} isAdministrator={isAdministrator}>{m.page(canEdit)}</WithAccess>} />)}
            {isAdministrator && administration.map((a) => <Route key={a.path} path={a.path} element={a.page} />)}
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </Box>
      </AppShell.Main>
    </AppShell>
  );
}

/** Data pages need access to at least one organisation. Without it they explain what to do. */
function WithAccess({ label, icon, isAdministrator, children }: { label: string; icon: Icon; isAdministrator: boolean; children: ReactNode }) {
  const organisations = useQuery({ queryKey: ['organisations'], queryFn: () => unwrap(client.GET('/api/organisations')) });
  if (organisations.data?.some((o) => o.lastSuccessfulSync !== null)) return children;
  if (organisations.data?.length)
    return <Stack><Empty icon={icon} title="No complete synchronisation yet">You have access to {organisations.data.map((o) => o.login).join(', ')}. Until a first synchronisation is complete, figures can be too low.</Empty>{children}</Stack>;
  return (
    <Page title={label}>
      <Loaded query={organisations}>
        {() => (
          <Empty icon={icon} title="You have no organisations yet">
            {isAdministrator ? <>Connect an organisation on the <Link to="/admin/organisations">Organisations</Link> page, then give people access on the <Link to="/admin/users">Users</Link> page. Administrators need access too.</> : 'Ask an administrator to give you access to an organisation.'}
          </Empty>
        )}
      </Loaded>
    </Page>
  );
}

const themes = [['light', 'Light', IconSun], ['dark', 'Dark', IconMoon], ['auto', 'Same as device', IconDeviceDesktop]] as const;

function ThemeMenu() {
  const { colorScheme, setColorScheme } = useMantineColorScheme();
  const CurrentIcon = themes.find(([value]) => value === colorScheme)![2];
  return (
    <Menu>
      <Menu.Target><ActionIcon variant="default" size="lg" aria-label="Theme"><CurrentIcon size={18} aria-hidden /></ActionIcon></Menu.Target>
      <Menu.Dropdown>
        {themes.map(([value, label, ThemeIcon]) => (
          <Menu.Item key={value} leftSection={<ThemeIcon size={16} aria-hidden />} onClick={() => setColorScheme(value)} fw={value === colorScheme ? 700 : undefined}>{label}</Menu.Item>
        ))}
      </Menu.Dropdown>
    </Menu>
  );
}

function AccountMenu({ user }: { user: SignedIn }) {
  const signOut = async () => { await unwrap(client.POST('/api/session/end')); window.location.assign('/'); };
  return (
    <Menu position="bottom-end">
      <Menu.Target><Button variant="default" aria-label={`Account: ${user.login}`}>{user.login}</Button></Menu.Target>
      <Menu.Dropdown>
        <Menu.Label>Role <Badge size="sm" variant="light">{user.role}</Badge></Menu.Label>
        <Menu.Item leftSection={<IconLogout size={16} aria-hidden />} onClick={() => void signOut()}>Sign out</Menu.Item>
      </Menu.Dropdown>
    </Menu>
  );
}
