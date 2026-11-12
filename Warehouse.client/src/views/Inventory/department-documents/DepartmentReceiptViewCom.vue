<script setup lang="ts">
import type {ColumnsConfig, Config} from 'datatables.net'
import DataTablesCore from 'datatables.net-bs4'
import DataTable from 'datatables.net-vue3'
import {computed, ref} from 'vue'
import DataTableFilters from '@/components/filters/DataTableFilters.vue'
import InventoryListToolbar from '@/components/InventoryListToolbar.vue'
import {useColumnVisibility} from '@/composables/useColumnVisibility'
import {useDataTableList} from '@/composables/useDataTableList'
import {useFilterState} from '@/composables/useFilterState'
import {usePermissions} from '@/composables/usePermissions'
import {isAbortError, useRequestChannel} from '@/composables/useRequestChannel'
import {useUnauthorizedRedirect} from '@/composables/useUnauthorizedRedirect'
import {
  departmentDocumentConfig,
  getDepartmentDocuments,
  getDepartmentOptions,
  getDepartmentMetrics,
  type DepartmentDocumentKind,
  type DepartmentDocument,
  type DepartmentItemRow,
  type DepartmentOptions,
  type DepartmentMetrics, getExitReasonLabel, getExitReasonLabel2
} from '@/services/departmentDocuments'
import {toast} from '@/services/toast'
import type {DataTableFilterDefinition} from '@/types/dataTableFilters'
import {createRowNumberColumn} from '@/utils/dataTable'
import {formatPersianDate, formatPersianNumber} from '@/utils/dateTime'
import {createInventoryTableOptions} from '@/utils/inventoryTable'
import '@/styles/inventory-list.css'
import '@/styles/inventory-metrics.css'
import DepartmentReciptFormModal
  from "@/views/Inventory/department-documents/DepartmentReciptFormModal.vue"

const props = defineProps<{ kind: DepartmentDocumentKind }>()
const settings = departmentDocumentConfig[props.kind]
DataTable.use(DataTablesCore)
type Mode = 'items' | 'documents'
const modes = [{value: 'items', label: 'بر اساس کالا'}, {value: 'documents', label: 'بر اساس سند'}]
const mode = ref<Mode>('items')
const {has} = usePermissions()
const canCreate = has(`${settings.prefix}Create`), canUpdate = has(`${settings.prefix}Update`),
  canDelete = has(`${settings.prefix}Delete`)
const {handleUnauthorized} = useUnauthorizedRedirect(settings.route)
const options = ref<DepartmentOptions>({warehouses: [], departments: [], people: [], reasons: []})
const optionsLoading = ref(false), optionsError = ref(''),
  metrics = ref<DepartmentMetrics | null>(null)
const formModal = ref<InstanceType<typeof DepartmentReciptFormModal> | null>(null)
const filters = useFilterState(() => list.reload(true))
const {applied: appliedFilters, search: quickSearch} = filters
const optionsChannel = useRequestChannel(), metricsChannel = useRequestChannel()

async function loadOptions(): Promise<boolean> {
  const controller = optionsChannel.begin();
  optionsLoading.value = true;
  optionsError.value = ''
  try {
    const result = await getDepartmentOptions(props.kind, controller.signal);
    if (optionsChannel.isCurrent(controller)) options.value = result;
    return true
  } catch (error) {
    if (!isAbortError(error) && !await handleUnauthorized(error)) optionsError.value = error instanceof Error ? error.message : 'دریافت اطلاعات فرم انجام نشد.';
    return false
  } finally {
    if (optionsChannel.isCurrent(controller)) {
      optionsLoading.value = false;
      optionsChannel.end(controller)
    }
  }
}

async function loadMetrics(): Promise<void> {
  const controller = metricsChannel.begin()
  try {
    const result = await getDepartmentMetrics(props.kind, controller.signal);
    if (metricsChannel.isCurrent(controller)) metrics.value = result
  } catch (error) {
    if (!isAbortError(error) && !await handleUnauthorized(error)) toast.error(error instanceof Error ? error.message : 'دریافت آمار انجام نشد.')
  } finally {
    if (metricsChannel.isCurrent(controller)) metricsChannel.end(controller)
  }
}

void loadOptions();
void loadMetrics()
const definitions = computed<DataTableFilterDefinition[]>(() => [
  {key: 'date', label: 'تاریخ سند', type: 'date-range'},
  {
    key: 'warehouseId',
    label: 'انبار',
    type: 'select',
    options: options.value.warehouses.map(value => ({value: value.id, label: value.title})),
    placeholder: 'همه انبارها'
  },
  {
    key: 'departmentId',
    label: 'واحد',
    type: 'select',
    options: options.value.departments.map(value => ({value: value.id, label: value.title})),
    placeholder: 'همه واحدها'
  },
  {
    key: 'personId',
    label: settings.personLabel,
    type: 'select',
    options: options.value.people.map(value => ({value: value.id, label: value.fullName})),
    placeholder: 'همه افراد'
  },
])

function dateRange() {
  const value = appliedFilters.value.date
  if (!value || typeof value !== 'object' || !('from' in value)) return {}
  const from = value.from, to = value.to
  const end = to ? new Date(`${to}T23:59:59.999`) : null
  return {
    dateFrom: from ? new Date(`${from}T00:00:00`).toISOString() : undefined,
    dateTo: end?.toISOString()
  }
}

const list = useDataTableList<DepartmentDocument | DepartmentItemRow>({
  errorMessage: 'دریافت اسناد انجام نشد.', onUnauthorized: handleUnauthorized,
  fetchPage: query => getDepartmentDocuments(props.kind, mode.value, {
    pageNumber: query.page,
    pageSize: query.pageSize,
    sortBy: query.sortBy,
    sortDescending: query.sortDescending,
    signal: query.signal,
    search: filters.searchQuery.value,
    warehouseId: filters.id('warehouseId'),
    departmentId: filters.id('departmentId'),
    personId: filters.id('personId'), ...dateRange()
  }),
})
const {table, loading} = list

function column(data: string, title: string, className = 'min-tablet-l', orderable = false): ColumnsConfig {
  return {
    data,
    name: data,
    title,
    className,
    orderable,
    defaultContent: '',
    render: ['date', 'productCode', 'productTitle', 'quantity', 'reason'].includes(data) ? undefined : DataTablesCore.render.text()
  }
}

const actions: ColumnsConfig = {
  data: null,
  name: 'actions',
  title: 'عملیات',
  className: 'all actions-cell',
  orderable: false,
  searchable: false
}
const reasonColumn: ColumnsConfig = {
  data: 'reason',       // نمایش
  name: 'reason',            // سورت روی enum
  title: 'علت خروج',
  className: 'min-tablet-l',
  orderable: true,
  defaultContent: '',
  render: DataTablesCore.render.text()
}
const common = () => [createRowNumberColumn('id'), column('date', 'تاریخ سند', 'all text-bold inventory-date-column', true), column('documentNumber', 'شماره سند', 'all', true),
  column('warehouseTitle', 'انبار'), column('departmentTitle', 'واحد'), column('personFullName', settings.personLabel)]
const columns: Record<Mode, ColumnsConfig[]> = {
  documents: [...common(), {
    data: 'items',
    name: 'itemCount',
    title: 'تعداد اقلام',
    className: 'min-tablet-l',
    orderable: false
  },
    column('description', 'توضیحات کلی', 'min-tablet-p inventory-wide-column'),
    actions],
  items: [...common(),
    column('productCode', 'کد کالا', 'min-tablet-l', true),
    column('productTitle', 'عنوان کالا', 'all inventory-product-title-column'),
    column('unitOfMeasureTitle', 'واحد کالا'), column('quantity', 'تعداد', 'min-tablet-l', true),
    column('assetNumber', 'شماره اموال'),
    column('reason', 'علت عودت','',true),
    column('description', 'توضیحات کالا', 'min-tablet-p inventory-wide-column'),
    column('documentDescription', 'توضیحات سند', 'min-desktop inventory-wide-column'),
    actions],
}
const visibility = useColumnVisibility<Mode>({
  storageKey: `warehouse.${props.kind}.hidden-columns.v1`,
  mode,
  columns,
  getApi: () => table.value?.dt,
  defaultHidden: {documents: ['description'], items: ['documentDescription']}
})


const {toggleable, menuOpen, isVisible, toggle, toggleMenu} = visibility
const tableOptions: Record<Mode, Config> = {
  items: createInventoryTableOptions({
    ajax: list.ajax,
    columns: visibility.resolvedColumns.items,
    emptyText: 'کالایی ثبت نشده است.',
    zeroText: 'کالایی با این مشخصات پیدا نشد.',
    loadingText: 'در حال دریافت اطلاعات…',
    order: {name: 'date', dir: 'desc'}
  }),
  documents: createInventoryTableOptions({
    ajax: list.ajax,
    columns: visibility.resolvedColumns.documents,
    emptyText: 'سندی ثبت نشده است.',
    zeroText: 'سندی با این مشخصات پیدا نشد.',
    loadingText: 'در حال دریافت اطلاعات…',
    order: {name: 'date', dir: 'desc'}
  }),
}
for (const value of Object.values(tableOptions)) value.lengthMenu = [10, 20, 50, 100]
const metricCards = [
  {key: 'todayItemCount', title: 'تعداد اقلام امروز', tone: 'teal'}, {
    key: 'todayDocumentCount',
    title: 'تعداد اسناد امروز',
    tone: 'violet'
  },
  {
    key: 'createdItemCount',
    title: 'اقلام ثبت‌شده امروز',
    tone: 'green'
  }, {key: 'createdDocumentCount', title: 'اسناد ثبت‌شده امروز', tone: 'rose'},
] as const

function onSaved(): void {
  list.reload(false);
  void loadMetrics();
  void loadOptions()
}

async function openCreate(): Promise<void> {
  if (await loadOptions()) formModal.value?.openCreate()
}

const documentId = (row: DepartmentDocument | DepartmentItemRow) => 'documentId' in row ? row.documentId : row.id
</script>

<template>
  <DepartmentReciptFormModal ref="formModal" :kind="kind" :options="options" @saved="onSaved"/>
  <div class="container-fluid users-page inventory-data-page department-document-page">
    <div class="page-titles">
      <ol class="breadcrumb">
        <li class="breadcrumb-item">
          <RouterLink to="/dashboard">داشبورد</RouterLink>
        </li>
        <li class="breadcrumb-item active">{{ settings.title }}</li>
      </ol>
    </div>
    <div class="card">
      <div class="card-header">
        <div><h4 class="card-title"><i :class="[settings.icon, 'mr-1']" aria-hidden="true"></i>
          {{ settings.title }}</h4>
          <p class="page-description mb-0 mt-1 text-muted">{{ settings.description }}</p></div>
        <InventoryListToolbar :mode="mode" :modes="modes" :entity-label="settings.singular"
                              :create-label="settings.createLabel" :can-create="canCreate"
                              :create-disabled="optionsLoading" :columns="toggleable[mode]"
                              :is-column-visible="isVisible" :column-menu-open="menuOpen"
                              @update:mode="mode = $event as Mode" @create="openCreate"
                              @toggle-column="toggle" @toggle-column-menu="toggleMenu"/>
      </div>

      <div class="card-body">
        <div class="row receipt-metrics" :aria-label="`آمار ${settings.singular}`">
          <div v-for="card in metricCards" :key="card.key" class="receipt-metrics__item">
            <div class="receipt-metric-card" :class="`receipt-metric-card--${card.tone}`">
              <div class="receipt-metric-card__content"><span
                class="receipt-metric-card__title">{{ card.title }}</span><strong
                class="receipt-metric-card__value">{{
                  metrics ? formatPersianNumber(metrics[card.key]) : '…'
                }}</strong></div>
            </div>
          </div>
        </div>
        <div v-if="optionsError" class="alert alert-danger" role="alert">{{ optionsError }}
          <button type="button" class="btn btn-link btn-sm" @click="loadOptions">تلاش دوباره
          </button>
        </div>
        <DataTableFilters v-model="appliedFilters" :definitions="definitions" :search="quickSearch"
                          :loading="loading"
                          search-placeholder="جستجو در شماره سند، کالا، واحد، انبار و توضیحات…"
                          @update:search="filters.onSearch" @apply="filters.onApply"
                          @clear="filters.onClear" @remove="filters.onRemove"/>
        <div class="users-table-container inventory-table-container"
             :class="`inventory-table-container--${mode === 'documents' ? 'receipts' : 'items'}`">

          <DataTable :key="mode" ref="table" :options="tableOptions[mode]"
                     class="display responsive nowrap table-striped table table-sm users-table inventory-data-table">
            <template #column-date="{ cellData }">
              <strong class="text-black">
                {{ formatPersianDate(cellData) }}
              </strong>
            </template>
            <template #column-documentNumber="{ cellData }"><span dir="ltr">{{ cellData }}</span>
            </template>
            <template #column-productCode="{ cellData }"><span dir="ltr">{{ cellData }}</span>
            </template>
            <template #column-productTitle="{ cellData }"><strong class="text-black">{{
                cellData
              }}</strong>
            </template>

            <template #column-quantity="{ cellData }"><span
              class="inventory-quantity-cell">{{ formatPersianNumber(cellData) }}</span>
            </template>

            <template #column-itemCount="{ cellData }"><span class="badge light badge-info">{{
                formatPersianNumber((cellData as DepartmentDocument['items']).length)
              }} کالا</span></template>


            <template #column-reason="{ cellData }">
                <span v-if="cellData" class="badge light badge-info">
             {{ getExitReasonLabel2(cellData) }}
              </span>
              <span v-else class="text-muted">-</span>
            </template>

            <template #column-actions="{ rowData }">
              <div class="d-flex">
                <button class="btn users-table__role-action" type="button"
                        :title="canUpdate ? 'ویرایش سند' : 'مشاهده سند'"
                        :aria-label="canUpdate ? 'ویرایش سند' : 'مشاهده سند'"
                        :disabled="formModal?.loading"
                        @click="formModal?.openEdit(documentId(rowData))"><i
                  :class="canUpdate ? 'las la-edit' : 'las la-eye'" aria-hidden="true"></i></button>
                <button v-if="canDelete" class="btn users-table__role-action text-danger"
                        type="button" title="حذف سند" aria-label="حذف سند"
                        @click="formModal?.removeDocument(documentId(rowData), rowData.concurrencyStamp)">
                  <i class="las la-trash" aria-hidden="true"></i></button>
              </div>
            </template>
          </DataTable>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.department-document-page :deep(.dt-layout-table > div) {
  max-height: 50vh;
  overflow: auto !important;
  overscroll-behavior: contain;
  scrollbar-width: thin;
}
</style>
