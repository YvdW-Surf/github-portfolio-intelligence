import { createTheme, MantineProvider } from '@mantine/core';
import '@mantine/core/styles.css';
import { QueryCache, QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router';
import { ApiError } from './api';
import { App } from './App';
import './app.css';

const queries: QueryClient = new QueryClient({
  // A 401 means the session ended, for example because access was removed: show the sign-in page.
  queryCache: new QueryCache({ onError: (e) => { if (e instanceof ApiError && e.status === 401) void queries.invalidateQueries({ queryKey: ['session'] }); } }),
  defaultOptions: { queries: { staleTime: 30_000, retry: (count, e) => count < 2 && !(e instanceof ApiError && e.status < 500) } },
});

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <MantineProvider theme={createTheme({ primaryColor: 'blue', defaultRadius: 'md' })} defaultColorScheme="auto">
      <QueryClientProvider client={queries}>
        {/* Filters are fields that live in the address: a delayed update would undo a tick for a moment and lose fast clicks. */}
        <BrowserRouter useTransitions={false}><App /></BrowserRouter>
      </QueryClientProvider>
    </MantineProvider>
  </StrictMode>,
);
