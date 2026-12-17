import { Link, useNavigate } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../api/client'
import type { DashboardInfo, DashboardRequest } from '../api/types'
import { ErrorBox } from '../components/Field'
import { Icon } from '../components/Icon'
import { examplePanels, panelsOf } from '../lib/dashboards'
import { formatAgo, plural } from '../lib/format'
import { dashboardsQuery } from '../lib/queries'

/** Dashboards saved on the server: own, shared by others, and a way to start a new one. */
export function DashboardListPage() {
  const { data, error, isPending } = useQuery(dashboardsQuery)
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const create = useMutation({
    mutationFn: (example: boolean) =>
      api<DashboardInfo>('/dashboards', {
        method: 'POST',
        json: {
          name: example ? 'Przegląd zakładu' : 'Nowy dashboard',
          description: null,
          shared: false,
          definition: { panels: example ? examplePanels() : [] },
        } satisfies DashboardRequest,
      }),
    onSuccess: (d) => {
      queryClient.invalidateQueries({ queryKey: ['dashboards'] })
      navigate(`/dashboards/${d.id}?edit=1`)
    },
  })

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Dashboardy</h1>
          <p className="muted">Własne widoki z wykresami, wartościami, tabelami i alertami z dowolnych trybów.</p>
        </div>
        <div className="page-actions">
          <button className="btn btn-ghost" disabled={create.isPending} onClick={() => create.mutate(false)}>
            Pusty dashboard
          </button>
          <button className="btn btn-primary" disabled={create.isPending} onClick={() => create.mutate(true)}>
            <Icon name="plus" /> Nowy z przykładu
          </button>
        </div>
      </div>
      <ErrorBox error={error ?? create.error} />
      {isPending ? (
        <p className="muted">Wczytywanie…</p>
      ) : data?.length === 0 ? (
        <div className="card empty">
          <p>Nie masz jeszcze dashboardów.</p>
          <p className="small">
            „Nowy z przykładu” tworzy dashboard z kilkoma panelami do przerobienia; każdy panel to zapytanie, np.{' '}
            <code>sensor:temperature | avg by mode</code>.
          </p>
        </div>
      ) : (
        <ul className="dash-list">
          {data?.map((d) => (
            <li key={d.id}>
              <Link to={`/dashboards/${d.id}`} className="dash-card">
                <span className="dash-card-name">{d.name}</span>
                {d.description && <span className="muted small">{d.description}</span>}
                <span className="dash-card-meta muted small">
                  {plural(panelsOf(d.definition).length, 'panel', 'panele', 'paneli')}, zmieniony{' '}
                  {formatAgo(d.updatedAt)}
                  {d.shared && (d.canEdit ? ', udostępniony' : `, od: ${d.ownerName}`)}
                </span>
              </Link>
            </li>
          ))}
        </ul>
      )}
    </>
  )
}
