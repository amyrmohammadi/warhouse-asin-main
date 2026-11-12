---
name: warehouse-frontend-vue-patterns
description: How the Vue 3 + TypeScript SPA is organised and the conventions every new screen must follow — session/permissions, per-service fetch wrappers and error types, DataTables server-side list plumbing, the filter contract shared with the API, selector/modals/toast components, Persian date & number utilities, router metadata, and known duplication/pitfalls.
whenToUse: Adding a view, route, service, composable, or changing any list/form/table behaviour in Warehouse.client.
---

# Frontend (Vue 3 + TS) patterns

## Shape

`src/` — `views/` (pages), `components/` (shared UI), `composables/` (state & behaviour), `services/` (one module per API resource), `types/`, `utils/`, `layouts/`, `router/`, `assets/`, `styles/`.

No Pinia/Vuex. State is a composable (`ref` inside a factory) or a module-level singleton in a service (`toast.ts`, `auth.ts`). `main.ts` installs the router and imports DataTables CSS + `assets/main.css` + `assets/style.css`; Mophy's CSS comes from `index.html`.

Alias `@` → `src`. Vite dev proxies `^/endpoint` (and `^/weatherforecast`) to `http://localhost:5189`; services always use absolute `/endpoint/...` paths.

## Services

Each resource exports: TS interfaces mirroring API DTOs (`camelCase`, enums as **string unions** e.g. `type InvoiceStatus = 'DoesNotHave' | 'HasInvoice'`), a `*Parameters` interface, `class XApiError extends Error` with `status` + `fieldErrors`, and thin functions over a **module-local, non-exported** `request<T>()`.

`request<T>` (copy `services/goodsReceipts.ts`, the most complete):
1. `getSession()` — no access token ⇒ 401 error.
2. `fetch` + `Authorization: Bearer`, forwards `AbortSignal`, rethrows `AbortError`, maps network failure to `XApiError(msg, 0)`.
3. `401` ⇒ `expireSession()`.
4. Envelope `ApiResult<T> = { isSuccess, messages, data }` ⇒ returns `data` (or `Blob` when `pdf`).
5. Error precedence: `messages[0]` → flattened `problem.errors` → `detail` → `title` → 403 fallback → caller fallback. `fieldErrors` keys are camel-cased so forms bind server validation directly.

Duplication is accepted: ~10 modules each carry their own `request`. If refactoring, migrate all of them in one change — half-migrated wrappers give inconsistent 401 handling. All strings are Persian literals; don't add i18n.

## Session & permissions

`services/auth.ts`: login/register/refresh, storage in `localStorage` (remember me) else `sessionStorage`, key `vue-clean-architecture.auth`, cross-tab sync via `BroadcastChannel('warehouse.auth-session')` (`restoreSessionFromOpenTab`), `synchronizeSessionPermissions()` → `/endpoint/auth/access`, `hasValidSession()`, `clearSession()`, `expireSession()`.

Gating is three-layered: route `meta.requiredPermission`, `DashboardLayout` menu `v-if`, and `const { has } = usePermissions()` for buttons. Backend side in `warehouse-auth-permissions`.

## List screens (the dominant page type)

Copy `GoodsIssuesView.vue` or `UnitsOfMeasure.vue`:

```
<ConfirmDialog ref="confirmation" />  <BaseModal …>   ← modals outside the card
<div class="page-titles"> breadcrumb (داشبورد / current) </div>
<div class="card">
  <div class="card-header"> title + InventoryListToolbar (view modes, export, print, create) </div>
  <div class="card-body">
    metric cards (optional)
    <DataTableFilters v-model="applied" :definitions="filterDefinitions" :search="search"
                      @update:search="onSearch" @apply="onApply" @remove="onRemove" @clear="onClear" />
    <DataTable :key="tableMode" ref="table" :options="tableOptionsByMode[tableMode]">
      <template #column-quantity="{ cellData }">…</template>
    </DataTable>
  </div>
</div>
```

- `useDataTableList({ fetchPage, errorMessage, onUnauthorized })` → `{ table, loading, ajax, reload }`. Converts DataTables' `start/length/order` into `{ page, pageSize, sortBy, sortDescending, signal }`, maps to `{ recordsTotal, recordsFiltered, data }`, cancels superseded requests (`useRequestChannel`), toasts errors, silently skips aborted ones. The **column `name`** is the server `sortBy` — set it deliberately.
- `useFilterState(onChange)` → `search`, `applied`, typed readers `text(key)/date(key)/numeric(key)/id(key)`, `selectedOption`/`selection` for server-search selects, and `onSearch/onApply/onRemove/onClear`.
- Filter definitions come from `types/dataTableFilters.ts`: `text`, `text-comparison`, `select`/`multiselect`, `date`, `date-range`, `date-comparison`, `boolean`, `numeric-comparison`. Serialized values (`{operator, value, valueTo}`) must match backend `TextFilter`/`NumericFilter`/`DateFilter`.
- Multi-view tables ("بر اساس کالا" / "بر اساس خروج"): `VIEW_MODES` + `tableMode` + `<DataTable :key="tableMode">` (re-mount refetches; don't reload manually) + `tableOptionsByMode`.
- Table options come from `createInventoryTableOptions` (`utils/inventoryTable.ts`) — see `mophy-ui-design-system`. Optional columns: `useColumnVisibility`.

## Reusable components

| Component | Key API |
|---|---|
| `BaseModal.vue` | `v-model`, `title`, `size: sm/md/lg/xl`, `persistent`, `busy`, `initialFocus`, `closeGuard()`, `closed` emit; focus trap + modal stack |
| `ConfirmDialog.vue` | imperative `ask({title,text})` via ref |
| `DataTableFilters.vue` | `definitions`, `modelValue`, `search`; emits `update:modelValue/search`, `apply`, `remove`, `clear` |
| `InventoryListToolbar.vue` | mode switch + export/print/create |
| `EntityHistoryModal.vue` | audit history of one row |
| `selectors/*` | `ProductSelect`, `SupplierSelect`, `PersonSelect`, `WarehouseSelect`, `UnitSelect`, `GoodsIssueDestinationSelect` — server-searched selects |
| `masterData/MasterDataCrudPage.vue` | generic CRUD page configured by UnitsOfMeasure, Suppliers, Warehouses, People, Departments, GoodsIssueDestinations |
| `toast.ts` + `ToastContainer.vue` | `toast.success/error/warning/info`; dedupes, max 4, errors 6 s |

## Utilities

- `utils/dateTime.ts`: `toLocalDate`, `toLocalDateTime`, `nowLocalDateTime`, `localDateTimeToIso`, `localDateToIso`, `formatPersianDate` (Intl `fa-IR-u-ca-persian`), `formatPersianNumber` (`fa-IR`, max 3 decimals).
- `PersianDatePicker.vue` wraps `vue3-persian-datetime-picker`: Jalali strings in the UI, ISO out via the helpers.
- `utils/currency.ts` `rialToTomanWords` (print amounts), `utils/download.ts`, `utils/pdfPrint.ts` (blob → print/open, revokes URL), `utils/dataTable.ts`, `utils/inventoryTable.ts`, `utils/entryFocus.ts` (keyboard flow in item grids).
- LTR cells: `<span dir="ltr">`; quantities `.inventory-quantity-cell`, free text `.inventory-description-cell`.

## Router

`src/router/index.ts`: `createWebHistory`, all pages lazy under `/dashboard` with Persian `meta.title` + `meta.requiredPermission`. Global `beforeEach`: restore session (incl. another tab) → login redirect with `?redirect=` → block `guestOnly` → `synchronizeSessionPermissions()` (failures tolerated, API still enforces) → permission check → else `/dashboard`; unknown paths → `/`.

Adding a page = route entry + `DashboardLayout` menu item (permission `computed`) + optional toolbar actions.

## Forms

`vee-validate` + `zod` are installed, but document forms use hand-rolled reactive state in `use<X>Form.ts` (`useGoodsReceiptForm`, `useGoodsIssueForm`, `useDepartmentDocumentForm`) plus `useFieldErrors` to attach server `fieldErrors`; item grids use `useEntryRows` + `entryFocus`. Keep the `concurrencyStamp` from the GET and send it back on save; on 409 show the conflict message and offer refresh instead of overwriting.

## Pitfalls

- Never `fetch` directly in a view — always via a service (auth header, 401, error envelope).
- `expireSession()` already redirects; don't toast a second error for 401.
- `:key`ed DataTables re-mount is the reload mechanism — don't also fetch on mount.
- `decimal` arrives as JSON number; format with `formatPersianNumber`, never `parseFloat` on a localized string.
- Date filters send `YYYY-MM-DD`; datetimes are ISO UTC. Never `toISOString()` a local picker value (DST bug noted in `dateTime.ts`).
- `views/MasterData/*.vue` are thin wrappers around `MasterDataCrudPage` — edit the shared component.
