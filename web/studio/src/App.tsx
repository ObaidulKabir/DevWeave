import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { AuthProvider } from './auth/AuthContext';
import { GuestOnly } from './components/GuestOnly';
import { RequireAuth } from './components/RequireAuth';
import { Shell } from './components/Shell';
import { AgentsPage } from './pages/AgentsPage';
import { CatalogPage } from './pages/CatalogPage';
import { CommercialPage } from './pages/CommercialPage';
import { ActivityPage } from './pages/ActivityPage';
import { AreaPage } from './pages/AreaPage';
import { CoordinationPage } from './pages/CoordinationPage';
import { DocumentsPage } from './pages/DocumentsPage';
import { EvidencePage } from './pages/EvidencePage';
import { KnowledgePage } from './pages/KnowledgePage';
import { LandingPage } from './pages/LandingPage';
import { LiveOperationsPage } from './pages/LiveOperationsPage';
import { LoginPage } from './pages/LoginPage';
import { PlanMapPage } from './pages/PlanMapPage';
import { PlanImportPage } from './pages/PlanImportPage';
import { PlanOutlinePage } from './pages/PlanOutlinePage';
import { PlanVersionsPage } from './pages/PlanVersionsPage';
import { PlatformPage } from './pages/PlatformPage';
import { RegisterPage } from './pages/RegisterPage';
import { ReportsPage } from './pages/ReportsPage';
import { SettingsPage } from './pages/SettingsPage';
import { SourceControlPage } from './pages/SourceControlPage';
import { SpecificationsPage } from './pages/SpecificationsPage';
import { TenantAppsPage } from './pages/TenantAppsPage';
import { TodayPage } from './pages/TodayPage';
import { WorkPage } from './pages/WorkPage';
import { WaitingProvider } from './lib/waiting';
import { WorkspaceProvider } from './workspace/WorkspaceContext';

export default function App() {
  return (
    <AuthProvider>
      <BrowserRouter>
        <Routes>
          <Route element={<GuestOnly />}>
            <Route path="/" element={<LandingPage />} />
            <Route path="/login" element={<LoginPage />} />
            <Route path="/register" element={<RegisterPage />} />
          </Route>

          <Route element={<RequireAuth />}>
            <Route
              element={
                <WorkspaceProvider>
                  <WaitingProvider>
                    <Shell />
                  </WaitingProvider>
                </WorkspaceProvider>
              }
            >
              <Route path="apps" element={<TenantAppsPage />} />
              <Route path="today" element={<TodayPage />} />
              <Route path="platform" element={<PlatformPage />} />
              <Route path="design" element={<AreaPage key="design" area="design" />} />
              <Route path="monitor" element={<AreaPage key="monitor" area="monitor" />} />
              <Route path="govern" element={<AreaPage key="govern" area="govern" />} />
              <Route path="setup" element={<AreaPage key="setup" area="setup" />} />
              <Route path="overview" element={<Navigate to="/today" replace />} />
              <Route path="plan-map" element={<PlanMapPage />} />
              <Route path="plan-outline" element={<PlanOutlinePage />} />
              <Route path="plan-import" element={<PlanImportPage />} />
              <Route path="plan-versions" element={<PlanVersionsPage />} />
              <Route path="knowledge" element={<KnowledgePage />} />
              <Route path="documents" element={<DocumentsPage />} />
              <Route path="specifications" element={<SpecificationsPage />} />
              <Route path="catalog" element={<CatalogPage />} />
              <Route path="relations" element={<Navigate to="/knowledge#relations" replace />} />
              <Route path="work" element={<WorkPage />} />
              <Route path="activity" element={<ActivityPage />} />
              <Route path="evidence" element={<EvidencePage />} />
              <Route path="access" element={<Navigate to="/agents" replace />} />
              <Route path="agents" element={<AgentsPage />} />
              <Route path="live" element={<LiveOperationsPage />} />
              <Route path="coordination" element={<CoordinationPage />} />
              <Route path="source-control" element={<SourceControlPage />} />
              <Route path="reports" element={<ReportsPage />} />
              <Route path="commercial" element={<CommercialPage />} />
              <Route path="settings" element={<SettingsPage />} />
              <Route path="*" element={<Navigate to="/today" replace />} />
            </Route>
          </Route>
        </Routes>
      </BrowserRouter>
    </AuthProvider>
  );
}
