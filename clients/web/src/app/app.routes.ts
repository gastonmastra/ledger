import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', loadComponent: () => import('./features/dashboard/dashboard-page').then((m) => m.DashboardPage) },
  { path: 'analysis', loadComponent: () => import('./features/analysis/analysis-page').then((m) => m.AnalysisPage) },
  { path: 'wallets', loadComponent: () => import('./features/wallets/wallets-page').then((m) => m.WalletsPage) },
  {
    path: 'transactions',
    loadComponent: () => import('./features/transactions/transactions-page').then((m) => m.TransactionsPage),
  },
  {
    path: 'investments',
    loadComponent: () => import('./features/investments/investments-page').then((m) => m.InvestmentsPage),
  },
  { path: 'debts', loadComponent: () => import('./features/debts/debts-page').then((m) => m.DebtsPage) },
  { path: 'contacts', loadComponent: () => import('./features/contacts/contacts-page').then((m) => m.ContactsPage) },
  {
    path: 'categories',
    loadComponent: () => import('./features/categories/categories-page').then((m) => m.CategoriesPage),
  },
  { path: 'tags', loadComponent: () => import('./features/tags/tags-page').then((m) => m.TagsPage) },
  { path: 'pending', loadComponent: () => import('./features/pending/pending-page').then((m) => m.PendingPage) },
  { path: 'changes', loadComponent: () => import('./features/changes/changes-page').then((m) => m.ChangesPage) },
  { path: 'activity', loadComponent: () => import('./features/activity/activity-page').then((m) => m.ActivityPage) },
  { path: 'reports', loadComponent: () => import('./features/reports/reports-page').then((m) => m.ReportsPage) },
  { path: 'settings', loadComponent: () => import('./features/settings/settings-page').then((m) => m.SettingsPage) },
  { path: '**', redirectTo: '' },
];
