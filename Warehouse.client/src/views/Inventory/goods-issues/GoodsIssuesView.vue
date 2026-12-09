<script setup lang="ts">
import type { ColumnsConfig, Config } from 'datatables.net'
import DataTablesCore from 'datatables.net-bs4'
import DataTable from 'datatables.net-vue3'
import DatePicker from 'vue3-persian-datetime-picker'
import ConfirmDialog from '@/components/ConfirmDialog.vue'
import BaseModal from '@/components/BaseModal.vue'
import EntityHistoryModal from '@/components/EntityHistoryModal.vue'
import type { EntityHistoryEntry } from '@/services/goodsReceipts'
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue'

import { highlightTableText } from '@/components/UseTableHighlight'
import DataTableFilters from '@/components/filters/DataTableFilters.vue'
import InventoryListToolbar from '@/components/InventoryListToolbar.vue'
import GoodsIssueDestinationSelect from '@/components/selectors/GoodsIssueDestinationSelect.vue'
import PersonSelect, { type PersonSelectOption } from '@/components/selectors/PersonSelect.vue'
import ProductSelect from '@/components/selectors/ProductSelect.vue'
import { useColumnVisibility } from '@/composables/useColumnVisibility'
import { useDataTableList } from '@/composables/useDataTableList'
import { useFilterState, type SetFilterValue } from '@/composables/useFilterState'
import { usePermissions } from '@/composables/usePermissions'
import { isAbortError, useRequestChannel } from '@/composables/useRequestChannel'
import { useUnauthorizedRedirect } from '@/composables/useUnauthorizedRedirect'
import type { GoodsIssueDestinationOption } from '@/services/goodsIssueDestinations'
import {
  getGoodsIssueHistory,
  setGoodsIssueFinalization,
  exportGoodsIssueItems,
  getGoodsIssues,
  getGoodsIssueMetrics,
  type GoodsIssueMetrics,
  getGoodsIssuePdf,
  printGoodsIssues,
  GOODS_ISSUE_EXIT_REASON_OPTIONS,
  type GoodsIssueImportSummary,
  type GoodsIssueExitReason,
  type GoodsIssue,
  type GoodsIssueItemRow,
  type GoodsIssueListParameters,
} from '@/services/goodsIssues'
import type { Product } from '@/services/products'
import { toast } from '@/services/toast'
import type { DataTableFilterDefinition, DataTableFilterValue } from '@/types/dataTableFilters'
import { createRowNumberColumn } from '@/utils/dataTable'
import { formatPersianDate, formatPersianNumber } from '@/utils/dateTime'
import { downloadBlob } from '@/utils/download'
import { printPdf } from '@/utils/pdfPrint'
import { createInventoryTableOptions } from '@/utils/inventoryTable'
import '@/styles/inventory-list.css'
import '@/styles/inventory-metrics.css'

import GoodsIssueFormModal from './GoodsIssueFormModal.vue'
import GoodsIssueImportModal from './GoodsIssueImportModal.vue'
import { useGoodsIssueOptions } from './useGoodsIssueOptions'

defineOptions({ name: 'GoodsIssuesView' })
DataTable.use(DataTablesCore)

type TableMode = 'items' | 'issues'
const VIEW_MODES = [
  { value: 'items', label: 'بر اساس کالا' },
  { value: 'issues', label: 'بر اساس خروج' },
]
const exitReasonLabels = new Map<GoodsIssueExitReason, string>(
  GOODS_ISSUE_EXIT_REASON_OPTIONS.map(option => [option.value, option.label]),
)
const exitReasonBadges: Record<GoodsIssueExitReason, string> = {
  Sample: 'badge-info',
  Purchase: 'badge-success',
  Sale: 'badge-danger',
  Services: 'badge-primary',
  Consignment: 'badge-secondary',
  Repair: 'badge-warning',
  Charge: 'badge-info',
  NotApproved: 'badge-danger',
  Other: 'badge-dark',
}

function exitReasonText(reason: GoodsIssueExitReason, legacyReason?: string | null): string {
  return legacyReason?.trim() || exitReasonLabels.get(reason) || 'سایر'
}

const { has } = usePermissions()
const canCreate = has('GoodsIssuesCreate')
const canUpdate = has('GoodsIssuesUpdate')
const canDelete = has('GoodsIssuesDelete')
const canFinalize = has('GoodsIssuesFinalize')
const canReopen = has('GoodsIssuesReopen')

const canExport = has('GoodsIssuesExport')
const canImport = has('GoodsIssuesImport')

const tableMode = ref<TableMode>('items')
const tableContainer = ref<HTMLElement | null>(null)
const formModal = ref<InstanceType<typeof GoodsIssueFormModal> | null>(null)
const editLoading = ref(false)
const deletingId = ref<string | null>(null)
const exporting = ref(false)
const printingId = ref<string | null>(null)
const printing = ref(false)
const importOpen = ref(false)
const finalizationOpen = ref(false)
const finalizationDay = ref('')
const finalizationBusy = ref(false)
const confirmation = ref<InstanceType<typeof ConfirmDialog> | null>(null)
const importFile = ref<File | null>(null)
const importSummary = ref<GoodsIssueImportSummary | null>(null)

const { handleUnauthorized } = useUnauthorizedRedirect('/dashboard/inventory/goods-issues')
const options = useGoodsIssueOptions(handleUnauthorized)
const { people, units, warehouses, loading: optionsLoading } = options
void options.load()

const filters = useFilterState(() => list.reload(true))
const { search: quickSearch, applied: appliedFilters } = filters

const filterDefinitions = computed<DataTableFilterDefinition[]>(() => [
  { key: 'quickFilter', label: 'فیلتر امروز', type: 'select', placeholder: 'همه روزها', options: [
    { value: 'Today', label: 'تاریخ خروج امروز' }, { value: 'CreatedToday', label: 'ثبت‌شده امروز' },
  ] },
  { key: 'issuedAt', label: 'تاریخ خروج', type: 'date-comparison' },
  { key: 'issueNumberFilter', label: 'کد خروج', type: 'text-comparison', placeholder: 'کد یا شماره خروج', maxlength: 100 },
  { key: 'productTitle', label: 'عنوان کالا', type: 'text-comparison', placeholder: 'جستجو و انتخاب کالا', maxlength: 256 },
  { key: 'productCode', label: 'کد کالا', type: 'text-comparison', placeholder: 'بخشی از کد کالا', maxlength: 100 },
  { key: 'quantity', label: 'تعداد', type: 'numeric-comparison', numericType: 'decimal', min: 0 },
  { key: 'exitReason', label: 'علت خروج', type: 'select', options: GOODS_ISSUE_EXIT_REASON_OPTIONS, placeholder: 'همه علل خروج' },
  { key: 'isReturnable', label: 'برگشت', type: 'boolean', trueLabel: 'دارد', falseLabel: 'ندارد' },
  { key: 'assetNumber', label: 'شماره اموال', type: 'text-comparison', placeholder: 'شماره اموال', maxlength: 100 },
  {
    key: 'destinationId', label: 'مقصد', type: 'select', placeholder: 'جستجو و انتخاب مقصد',
    options: filters.selectedOption('destinationId'),
  },
  { key: 'deliveringUnit', label: 'واحد تحویل‌دهنده', type: 'text-comparison', placeholder: 'واحد تحویل‌دهنده', maxlength: 200 },
  {
    key: 'issuerId', label: 'خارج‌کننده', type: 'select', placeholder: 'همه خارج‌کنندگان',
    options: people.value.map(person => ({ value: person.id, label: person.fullName })),
  },
])

function currentFilterParameters(): GoodsIssueListParameters {
  return {
    search: filters.searchQuery.value,
    quickFilter: filters.id('quickFilter') as GoodsIssueListParameters['quickFilter'],
    issuedAt: filters.date('issuedAt'),
    issueNumberFilter: filters.text('issueNumberFilter'),
    productTitle: filters.text('productTitle'),
    productCode: filters.text('productCode'),
    quantity: filters.numeric('quantity'),
    assetNumber: filters.text('assetNumber'),
    destinationId: filters.id('destinationId'),
    deliveringUnit: filters.text('deliveringUnit'),
    issuerId: filters.id('issuerId'),
    isReturnable: typeof appliedFilters.value.isReturnable === 'boolean' ? appliedFilters.value.isReturnable : undefined,
    exitReasons: filters.id('exitReason')
      ? [filters.id('exitReason') as GoodsIssueExitReason] : undefined,
  }
}

const list = useDataTableList<GoodsIssue | GoodsIssueItemRow>({
  errorMessage: 'دریافت اطلاعات خروج کالا انجام نشد.',
  onUnauthorized: handleUnauthorized,
  fetchPage: query => getGoodsIssues(tableMode.value, {
    ...currentFilterParameters(),
    pageNumber: query.page,
    pageSize: query.pageSize,
    sortBy: query.sortBy,
    sortDescending: query.sortDescending,
    signal: query.signal,
  }),
})
const { table, loading: listLoading } = list

const metrics = ref<GoodsIssueMetrics | null>(null)
const metricsLoading = ref(false)
const metricsChannel = useRequestChannel()
const metricCards = [
  { key: 'todayItemCount', title: 'اقلام خروجی امروز', tone: 'blue', mode: 'items', filter: 'Today' },
  { key: 'todayDocumentCount', title: 'اسناد خروجی امروز', tone: 'teal', mode: 'issues', filter: 'Today' },
  { key: 'todayCreatedItemCount', title: 'اقلام خروجی ثبت‌شده امروز', tone: 'amber', mode: 'items', filter: 'CreatedToday' },
  { key: 'todayCreatedDocumentCount', title: 'اسناد خروجی ثبت‌شده امروز', tone: 'violet', mode: 'issues', filter: 'CreatedToday' },
] as const
type MetricCard = typeof metricCards[number]

async function loadMetrics(): Promise<void> {
  const controller = metricsChannel.begin()
  metricsLoading.value = true
  try {
    const result = await getGoodsIssueMetrics(controller.signal)
    if (metricsChannel.isCurrent(controller)) metrics.value = result
  } catch (error) {
    if (isAbortError(error)) return
    if (await handleUnauthorized(error)) return
    toast.error(error instanceof Error ? error.message : 'دریافت آمار خروج کالا انجام نشد.')
  } finally {
    if (metricsChannel.isCurrent(controller)) { metricsChannel.end(controller); metricsLoading.value = false }
  }
}

function isMetricActive(card: MetricCard): boolean {
  return tableMode.value === card.mode && filters.id('quickFilter') === card.filter
}

function toggleMetric(card: MetricCard): void {
  const active = isMetricActive(card)
  quickSearch.value = ''
  appliedFilters.value = active ? {} : { quickFilter: card.filter }
  if (!active && tableMode.value !== card.mode) tableMode.value = card.mode
  else list.reload(true)
}

void loadMetrics()

const asId = (value: DataTableFilterValue | undefined): string | null =>
  typeof value === 'string' && value ? value : null

function selectProductFilter(product: Product, setValue: SetFilterValue): void {
  filters.setSelection('productTitle', { id: product.id, text: product.title })
  setValue({ operator: 'eq', value: product.title })
}

function clearProductFilter(setValue: SetFilterValue): void {
  filters.setSelection('productTitle', { id: null, text: '' })
  setValue(null)
}

function selectDestinationFilter(destination: GoodsIssueDestinationOption, setValue: SetFilterValue): void {
  filters.setSelection('destinationId', { id: destination.id, text: destination.title })
  setValue(destination.id)
}

const rowNumber: ColumnsConfig = {
  ...createRowNumberColumn('id'),
  className: 'min-tablet-p text-center data-table-row-number',
}
const actions = (data: string): ColumnsConfig => ({
  data,
  name: 'actions',
  title: 'عملیات',
  className: 'min-tablet-p text-center actions-cell',
  orderable: false,
  searchable: false,
})

const columns: Record<TableMode, ColumnsConfig[]> = {
  issues: [
    rowNumber,
    { data: 'issueNumber', name: 'issueNumber', title: 'کد خروج', className: 'all' },
    { data: 'issuedAtUtc', name: 'issuedAtUtc', title: 'تاریخ خروج', className: 'all text-bold inventory-date-column' },
    { data: 'issuerFullName', name: 'issuerFullName', title: 'خارج‌کننده', className: 'min-tablet-l' },
    { data: 'description', name: 'description', title: 'توضیحات کلی', className: 'min-tablet-p inventory-wide-column', orderable: false },
    { data: 'items', name: 'itemCount', title: 'تعداد اقلام', className: 'min-tablet-l text-bold', orderable: false },
    actions('id'),
  ],
  items: [
    rowNumber,
    { data: 'issuedAtUtc', name: 'issuedAtUtc', title: 'تاریخ خروج', className: 'all text-bold inventory-date-column' },
    { data: 'issueNumber', name: 'issueNumber', title: 'کد خروج', className: 'all' },
    { data: 'issueDescription', name: 'issueDescription', title: 'توضیحات کلی', className: 'min-tablet-p inventory-wide-column', orderable: false },
    { data: 'productCode', name: 'productCode', title: 'کد کالا', className: 'min-tablet-l' },
    { data: 'productTitle', name: 'productTitle', title: 'عنوان کالا', className: 'min-tablet-p inventory-product-title-column' },
    { data: 'quantity', name: 'quantity', title: 'تعداد', className: 'min-tablet-l text-bold' },
    { data: 'warehouseTitle', name: 'warehouseTitle', title: 'انبار خروج', className: 'min-tablet-l', defaultContent: '', orderable: false },
    { data: 'assetNumber', name: 'assetNumber', title: 'شماره اموال', className: 'min-tablet-l' },
    { data: 'destinationTitle', name: 'destinationTitle', title: 'مقصد', className: 'min-tablet-l' },
    { data: 'shippingLocationTitle', name: 'shippingLocationTitle', title: 'مکان ارسال', className: 'min-tablet-l goods-issue-location-column', width: '220px' },
    { data: 'exitReason', name: 'exitReason', title: 'علت خروج', className: 'min-tablet-p goods-issue-exit-reason-column', width: '1%', orderable: false },
    { data: 'description', name: 'description', title: 'توضیحات', className: 'min-tablet-p inventory-wide-column', orderable: false },
    { data: 'deliveringUnit', name: 'deliveringUnit', title: 'واحد تحویل‌دهنده', className: 'min-desktop' },
    { data: 'isReturnable', name: 'isReturnable', title: 'برگشت دارد', className: 'min-desktop text-center' },
    { data: 'returnAtUtc', name: 'returnAtUtc', title: 'تاریخ عودت', className: 'min-desktop' },
    { data: 'issuerFullName', name: 'issuerFullName', title: 'خارج‌کننده', className: 'min-desktop' },
    actions('goodsIssueId'),
  ],
}

const visibility = useColumnVisibility<TableMode>({
  storageKey: 'warehouse.goods-issues.hidden-columns.v2',
  mode: tableMode,
  columns,
  getApi: () => table.value?.dt,
  defaultHidden: { issues: ['description'], items: ['issueDescription'] },
})
const {
  menuOpen,
  toggleable,
  isVisible: isColumnVisible,
  toggle: toggleColumn,
  toggleMenu,
  closeMenu,
} = visibility

let highlightFrame: number | null = null
function refreshHighlight(): void {
  if (highlightFrame !== null) cancelAnimationFrame(highlightFrame)
  void nextTick(() => {
    highlightFrame = requestAnimationFrame(() => {
      highlightFrame = requestAnimationFrame(() => {
        highlightFrame = null
        highlightTableText(tableContainer.value, quickSearch.value)
      })
    })
  })
}

function tableOptions(mode: TableMode): Config {
  return createInventoryTableOptions({
    ajax: list.ajax,
    columns: visibility.resolvedColumns[mode],
    order: { name: 'issueNumber', dir: 'asc' },
    emptyText: mode === 'items' ? 'هنوز کالایی از انبار خارج نشده است.' : 'هنوز خروج کالایی ثبت نشده است.',
    loadingText: 'در حال دریافت تاریخچه خروج کالا...',
    zeroText: 'خروج کالایی پیدا نشد.',
    onDraw: refreshHighlight,
  })
}

const tableOptionsByMode: Record<TableMode, Config> = {
  items: tableOptions('items'),
  issues: tableOptions('issues'),
}

watch(tableMode, () => {
  closeMenu()
})

async function changeFinalization(finalized: boolean, row?: GoodsIssue | GoodsIssueItemRow): Promise<void> {
  if (finalizationBusy.value || (finalized ? !canFinalize : !canReopen)) return
  if (!row && !finalizationDay.value) {
    toast.error('روز خروج را انتخاب کنید.')
    return
  }
  const title = finalized ? 'تأیید نهایی' : 'برگشت از تأیید نهایی'
  const target = row ? 'سند ' + row.issueNumber : 'تمام اسناد روز ' + formatPersianDate(finalizationDay.value)
  finalizationBusy.value = true
  try {
    if (!await confirmation.value?.ask({
      title: title + ' ' + target,
      text: finalized ? 'وضعیت سند به تأیید نهایی تغییر می‌کند.' : 'وضعیت تأیید نهایی سند برداشته می‌شود.',
    })) return
    const count = await setGoodsIssueFinalization(finalized, row
      ? { id: 'goodsIssueId' in row ? row.goodsIssueId : row.id, concurrencyStamp: row.concurrencyStamp }
      : { day: finalizationDay.value })
    toast.success(count ? title + ' برای ' + formatPersianNumber(count) + ' سند انجام شد.' : 'سندی برای تغییر وضعیت وجود نداشت.')
    if (!row) finalizationOpen.value = false
    list.reload(false)
  } catch (error) {
    if (await handleUnauthorized(error)) return
    toast.error(error instanceof Error ? error.message : 'تغییر تأیید نهایی انجام نشد.')
    list.reload(false)
  } finally {
    finalizationBusy.value = false
  }
}
async function openCreate(): Promise<void> {
  if (!await options.load()) return
  formModal.value?.openCreate()
}

async function openEdit(row: GoodsIssue | GoodsIssueItemRow): Promise<void> {
  if (!canUpdate || finalizationBusy.value || editLoading.value) return
  editLoading.value = true
  try {
    if (!await options.load()) return
    await formModal.value?.openEdit(row)
  } finally {
    editLoading.value = false
  }
}

async function removeDocument(row: GoodsIssue | GoodsIssueItemRow): Promise<void> {
  if (!canDelete || finalizationBusy.value || deletingId.value) return
  const id = 'goodsIssueId' in row ? row.goodsIssueId : row.id
  deletingId.value = id
  try {
    await formModal.value?.removeDocument(row)
  } finally {
    deletingId.value = null
  }
}

function onSaved(reason: 'created' | 'updated' | 'deleted'): void {
  void loadMetrics()
  void options.reload()
  list.reload(reason === 'created')
}

const printChannel = useRequestChannel()
const listPrintChannel = useRequestChannel()
async function printItems(): Promise<void> {
  if (!canExport || printing.value) return
  const mode = tableMode.value
  const selectedColumns = columns[mode]
    .map(column => String(column.name ?? ''))
    .filter(key => key && key !== 'actions' && isColumnVisible(key))
  if (!selectedColumns.length) {
    toast.error('حداقل یک ستون برای چاپ انتخاب کنید.')
    return
  }
  const controller = listPrintChannel.begin()
  printing.value = true
  const order = table.value?.dt.order()[0]
  const sortBy = order ? String(columns[mode][order[0]]?.name ?? '') : undefined
  try {
    const pdf = await printGoodsIssues(mode, selectedColumns, {
      ...currentFilterParameters(), sortBy, sortDescending: order ? order[1] === 'desc' : undefined,
      signal: controller.signal,
    })
    await printPdf(pdf, 'چاپ خروج کالا', controller.signal)
  } catch (error) {
    if (isAbortError(error)) return
    if (await handleUnauthorized(error)) return
    toast.error(error instanceof Error ? error.message : 'آماده‌سازی چاپ انجام نشد.')
  } finally {
    if (listPrintChannel.isCurrent(controller)) { listPrintChannel.end(controller); printing.value = false }
  }
}

async function printDocument(row: GoodsIssue | GoodsIssueItemRow): Promise<void> {
  if (!canExport || printingId.value) return
  const controller = printChannel.begin()
  const id = 'goodsIssueId' in row ? row.goodsIssueId : row.id
  printingId.value = id
  try {
    const pdf = await getGoodsIssuePdf(id, controller.signal)
    await printPdf(pdf, `چاپ سند خروج ${row.issueNumber}`, controller.signal)
  } catch (error) {
    if (isAbortError(error)) return
    if (await handleUnauthorized(error)) return
    toast.error(error instanceof Error ? error.message : 'چاپ سند خروج انجام نشد.')
  } finally {
    if (printChannel.isCurrent(controller)) {
      printChannel.end(controller)
      printingId.value = null
    }
  }
}

const exportChannel = useRequestChannel()
function onImportFile(file: File): void {
  if (!canImport) return
  if (!/\.(xlsx|xlsm)$/i.test(file.name) || file.size === 0 || file.size > 50 * 1024 * 1024) {
    toast.error('فایل xlsx یا xlsm غیرخالی با حجم حداکثر ۵۰ مگابایت انتخاب کنید.')
    return
  }
  importFile.value = file
  importOpen.value = true
}

function onImportOpenChange(open: boolean): void {
  importOpen.value = open
  if (!open) importFile.value = null
}

function onImported(summary: GoodsIssueImportSummary): void {
  importSummary.value = summary
  if (summary.importedIssueCount > 0) {
    void loadMetrics()
    void options.reload()
    list.reload(true)
    toast.success(`${summary.importedIssueCount} سند خروج و ${summary.importedItemCount} قلم کالا ثبت شد.`)
  }
}

async function exportItems(): Promise<void> {
  const controller = exportChannel.begin()
  exporting.value = true
  try {
    const file = await exportGoodsIssueItems({ ...currentFilterParameters(), signal: controller.signal })
    downloadBlob(file, `goods-issues-${new Date().toISOString().slice(0, 10)}.xlsx`)
  } catch (error) {
    if (isAbortError(error)) return
    if (await handleUnauthorized(error)) return
    toast.error(error instanceof Error ? error.message : 'دریافت خروجی Excel انجام نشد.')
  } finally {
    if (exportChannel.isCurrent(controller)) {
      exportChannel.end(controller)
      exporting.value = false
    }
  }
}

onBeforeUnmount(() => {
  if (highlightFrame !== null) cancelAnimationFrame(highlightFrame)
})
const historyOpen = ref(false)
const historyLoading = ref(false)
const historyError = ref('')
const historyTitle = ref('')
const historyEntries = ref<EntityHistoryEntry[]>([])
const historyChannel = useRequestChannel()
async function openHistory(row: GoodsIssue | GoodsIssueItemRow): Promise<void> {
  const controller = historyChannel.begin()
  historyOpen.value = true; historyLoading.value = true; historyError.value = ''; historyEntries.value = []
  historyTitle.value = row.issueNumber
  try {
    const history = await getGoodsIssueHistory('goodsIssueId' in row ? row.goodsIssueId : row.id, controller.signal)
    if (!historyChannel.isCurrent(controller)) return
    historyTitle.value = history.itemTitle; historyEntries.value = history.entries
  } catch (error) {
    if (!isAbortError(error) && historyChannel.isCurrent(controller) && !await handleUnauthorized(error)) historyError.value = error instanceof Error ? error.message : 'دریافت تاریخچه انجام نشد.'
  } finally { if (historyChannel.isCurrent(controller)) { historyChannel.end(controller); historyLoading.value = false } }
}
function closeHistory(): void { historyChannel.abort(); historyOpen.value = false; historyLoading.value = false }
</script>

<template>
  <ConfirmDialog ref="confirmation" />
  <EntityHistoryModal :open="historyOpen" :title="historyTitle" :loading="historyLoading" :error="historyError" :entries="historyEntries" @close="closeHistory" />
  <BaseModal v-model="finalizationOpen" title="تأیید نهایی اسناد یک روز" :busy="finalizationBusy" initial-focus=".close">
    <label>روز خروج</label>
    <DatePicker v-model="finalizationDay" type="date" format="YYYY-MM-DD"
                :auto-submit="true"
                display-format="jYYYY/jMM/jDD" placeholder="روز خروج را انتخاب کنید"
                :disabled="finalizationBusy" color="#2563eb" />
    <p class="text-muted small mt-3 mb-0">
      عملیات شامل تمام اسناد روز انتخاب‌شده است و به صفحه فعلی یا فیلترهای جدول محدود نمی‌شود.
    </p>
    <template #footer="{ close }">
      <button class="btn btn-light btn-sm finalization-modal-button" type="button" :disabled="finalizationBusy" @click="close">بستن</button>
      <button v-if="canReopen" class="btn btn-outline-warning btn-sm finalization-modal-button" type="button"
              :disabled="!finalizationDay || finalizationBusy || editLoading || deletingId !== null"
              @click="changeFinalization(false)">برگشت از تأیید نهایی</button>
      <button v-if="canFinalize" class="btn btn-success btn-sm finalization-modal-button" type="button"
              :disabled="!finalizationDay || finalizationBusy || editLoading || deletingId !== null"
              @click="changeFinalization(true)">
        <span v-if="finalizationBusy" class="spinner-border spinner-border-sm" aria-hidden="true"></span>
        تأیید نهایی اسناد روز
      </button>
    </template>
  </BaseModal>
  <Teleport to="body">
    <div v-if="printingId !== null" class="goods-issue-print-loading" role="status" aria-live="polite" aria-busy="true" dir="rtl">
      <div class="goods-issue-print-loading__content">
        <span class="spinner-border text-primary" aria-hidden="true"></span>
        <span>در حال آماده‌سازی چاپ سند خروج…</span>
      </div>
    </div>
  </Teleport>
  <GoodsIssueFormModal ref="formModal" :people="people" :units="units" :warehouses="warehouses" :print-document="printDocument" @saved="onSaved" />
  <GoodsIssueImportModal :model-value="importOpen" :file="importFile" @update:model-value="onImportOpenChange"
                         @imported="onImported" />

  <div class="container-fluid users-page goods-issues-page inventory-data-page">
    <div class="page-titles">
      <ol class="breadcrumb">
        <li class="breadcrumb-item"><RouterLink to="/dashboard">داشبورد</RouterLink></li>
        <li class="breadcrumb-item active"><span>تاریخچه خروج کالا</span></li>
      </ol>
    </div>

    <div class="card">
      <div class="card-header">
        <div>
          <h4 class="card-title"><i class="las la-dolly-flatbed mr-1"></i> تاریخچه خروج کالا</h4>
          <p class="page-description mb-0 mt-1 text-muted">ثبت و پیگیری اسناد و ردیف‌های مستقل خروج کالا</p>
        </div>
        <InventoryListToolbar :mode="tableMode" :modes="VIEW_MODES" entity-label="خروجی کالا"
                              create-label="ثبت خروج کالا" :can-create="canCreate" :can-import="canImport" :can-export="canExport"
                              :create-disabled="optionsLoading" :exporting="exporting"
                              :can-print="canExport" :printing="printing"
                              :columns="toggleable[tableMode]" :is-column-visible="isColumnVisible"
                              :column-menu-open="menuOpen"
                              @update:mode="tableMode = $event as TableMode" @create="openCreate" @import="onImportFile" @export="exportItems"
                              @print="printItems" @toggle-column="toggleColumn" @toggle-column-menu="toggleMenu">
          <template v-if="canFinalize || canReopen" #create-actions>
            <button class="btn btn-outline-success btn-sm" type="button" title="تأیید نهایی اسناد" aria-label="تأیید نهایی اسناد" :disabled="finalizationBusy"
                    @click="finalizationOpen = true">
              <i class="las la-check-circle" aria-hidden="true"></i>
              <span>تأیید نهایی اسناد</span>
            </button>
          </template>
        </InventoryListToolbar>
      </div>

      <div class="card-body">
        <div class="row receipt-metrics" aria-label="آمار خروج کالا">
          <div v-for="card in metricCards" :key="card.key" class="receipt-metrics__item">
            <button type="button" class="receipt-metric-card"
                    :class="[`receipt-metric-card--${card.tone}`, { 'receipt-metric-card--active': isMetricActive(card) }]"
                    :aria-pressed="isMetricActive(card)" :title="card.title" @click="toggleMetric(card)">
              <div class="receipt-metric-card__content">
                <span class="receipt-metric-card__title">{{ card.title }}</span>
                <strong class="receipt-metric-card__value" :aria-busy="metricsLoading">
                  {{ metrics ? formatPersianNumber(metrics[card.key]) : '—' }}
                </strong>
              </div>
            </button>
          </div>
        </div>
        <div v-if="importSummary" class="alert" :class="importSummary.invalidRows.length ? 'alert-danger' : 'alert-success'" role="status">
          <template v-if="importSummary.invalidRows.length">
            <p>هیچ سند یا خارج‌کننده‌ای ثبت نشد. خطاها را اصلاح و فایل را دوباره ارسال کنید.</p>
            <ul class="mb-0 import-errors">
              <li v-for="row in importSummary.invalidRows" :key="`${row.sheet}-${row.rowNumber}`">
                شیت {{ row.sheet }}، ردیف {{ row.rowNumber }}: {{ row.message }}
              </li>
            </ul>
          </template>
          <template v-else>
            {{ importSummary.importedIssueCount }} سند خروج، {{ importSummary.importedItemCount }} قلم کالا و
            {{ importSummary.createdIssuerCount }} خارج‌کنندهٔ جدید ثبت شد.
          </template>
        </div>
        <DataTableFilters v-model="appliedFilters" :definitions="filterDefinitions" :search="quickSearch"
                          :loading="listLoading"
                          search-placeholder="جستجو در کد خروج، کالا، مقصد، مکان ارسال و خارج‌کننده..."
                          @update:search="filters.onSearch" @apply="filters.onApply" @clear="filters.onClear"
                          @remove="filters.onRemove">
          <template #filter-productTitle="{ setValue, error }">
            <ProductSelect :model-value="filters.selection('productTitle').id"
                           :text="filters.selection('productTitle').text" label="عنوان کالا"
                           placeholder="جستجو و انتخاب کالا" size="sm" :error="error"
                           @update:model-value="filters.setSelection('productTitle', { id: $event })"
                           @update:text="filters.setSelection('productTitle', { text: $event })"
                           @select="selectProductFilter($event, setValue)" @clear="clearProductFilter(setValue)" />
          </template>
          <template #filter-destinationId="{ value, setValue, error }">
            <GoodsIssueDestinationSelect :model-value="asId(value)"
                                         :text="filters.selection('destinationId').text" label="مقصد"
                                         placeholder="جستجو و انتخاب مقصد" size="sm" :error="error"
                                         @update:model-value="setValue($event)"
                                         @update:text="filters.setSelection('destinationId', { text: $event })"
                                         @select="selectDestinationFilter($event, setValue)"
                                         @clear="filters.setSelection('destinationId', { id: null, text: '' }); setValue(null)" />
          </template>
          <template #filter-issuerId="{ value, setValue, error }">
            <PersonSelect :model-value="asId(value)" :text="filters.selection('issuerId').text" :options="people"
                          label="خارج‌کننده" placeholder="جستجو و انتخاب خارج‌کننده" size="sm" :error="error"
                          @update:model-value="setValue($event)"
                          @update:text="filters.setSelection('issuerId', { text: $event })"
                          @select="(person: PersonSelectOption) => { filters.setSelection('issuerId', { id: person.id, text: person.fullName }); setValue(person.id) }" />
          </template>
        </DataTableFilters>

        <div ref="tableContainer" class="users-table-container inventory-table-container p-2"
             :class="`inventory-table-container--${tableMode}`">
          <DataTable :key="tableMode" ref="table" :options="tableOptionsByMode[tableMode]"
                     class="display responsive nowrap table-striped table table-sm users-table inventory-data-table">
            <template #column-issuedAtUtc="{ cellData }"><strong class="text-black">{{ formatPersianDate(cellData) }}</strong></template>
            <template #column-issueNumber="{ cellData }"><span dir="ltr">{{ cellData }}</span></template>
            <template #column-productCode="{ cellData }"><span dir="ltr">{{ cellData }}</span></template>
            <template #column-productTitle="{ cellData }">
              <strong class="text-black" :title="String(cellData ?? '')">{{ cellData ?? '' }}</strong>
            </template>
            <template #column-quantity="{ cellData }"><span class="inventory-quantity-cell">{{ formatPersianNumber(cellData) }}</span></template>
            <template #column-assetNumber="{ cellData }"><span dir="ltr">{{ cellData ?? '' }}</span></template>
            <template #column-shippingLocationTitle="{ cellData }">
              <span class="goods-issue-location-text" :title="String(cellData ?? '')">{{ cellData ?? '' }}</span>
            </template>
            <template #column-exitReason="{ cellData, rowData }">
              <span class="badge light badge-pill goods-issue-exit-reason-chip"
                    :class="exitReasonBadges[cellData as GoodsIssueExitReason] || 'badge-dark'"
                    :title="exitReasonText(cellData as GoodsIssueExitReason, (rowData as GoodsIssueItemRow).legacyExitReason)">
                {{ exitReasonText(cellData as GoodsIssueExitReason, (rowData as GoodsIssueItemRow).legacyExitReason) }}
              </span>
            </template>
            <template #column-description="{ cellData }"><span class="inventory-description-cell" :title="cellData || ''">{{ cellData ?? '' }}</span></template>
            <template #column-issueDescription="{ cellData }"><span class="inventory-description-cell" :title="cellData || ''">{{ cellData ?? '' }}</span></template>
            <template #column-returnAtUtc="{ cellData }">{{ formatPersianDate(cellData) }}</template>
            <template #column-isReturnable="{ cellData }">
              <span class="badge" :class="cellData ? 'light badge-success' : 'light badge-secondary'">{{ cellData ? 'بله' : 'خیر' }}</span>
            </template>
            <template #column-itemCount="{ cellData }"><span class="badge light badge-info">{{ (cellData as GoodsIssue['items']).length }} کالا</span></template>
            <template #column-actions="{ rowData }">
              <div class="d-flex justify-content-center">
                <button class="btn users-table__role-action finalization-toggle" type="button"
                        :class="{ 'finalization-toggle--approved': rowData.isFinalized }"
                        :title="rowData.isFinalized ? 'تأیید نهایی شده؛ برگشت از تأیید' : 'تأیید نهایی سند'"
                        :aria-label="rowData.isFinalized ? 'برگشت سند از تأیید نهایی' : 'تأیید نهایی سند'"
                        :aria-pressed="rowData.isFinalized"
                        :disabled="finalizationBusy || editLoading || deletingId !== null || (rowData.isFinalized ? !canReopen : !canFinalize)"
                        @click="changeFinalization(!rowData.isFinalized, rowData)">
                  <svg width="20" height="20" viewBox="0 0 24 24" aria-hidden="true">
                    <circle v-if="rowData.isFinalized" cx="12" cy="12" r="11" fill="currentColor" />
                    <path d="m6.5 12 3.5 3.5 7.5-7.5" fill="none"
                          :stroke="rowData.isFinalized ? 'white' : 'currentColor'"
                          :stroke-width="rowData.isFinalized ? 3 : 1.8" stroke-linecap="round" stroke-linejoin="round" />
                  </svg>
                </button>
                <button v-if="canExport" class="btn users-table__role-action" type="button" title="چاپ سند خروج"
                        aria-label="چاپ سند خروج" :disabled="printingId !== null"
                        @click="printDocument(rowData)">
                  <span v-if="printingId === ('goodsIssueId' in rowData ? rowData.goodsIssueId : rowData.id)"
                        class="spinner-border spinner-border-sm" aria-hidden="true"></span>
                  <i v-else class="las la-print" aria-hidden="true"></i>
                </button>
                <button class="btn users-table__role-action" type="button" title="تاریخچه تغییرات سند خروج" aria-label="تاریخچه تغییرات سند خروج" :disabled="historyLoading" @click="openHistory(rowData)"><i class="las la-history" aria-hidden="true"></i></button>
                <button v-if="canUpdate" class="btn users-table__role-action" type="button" title="ویرایش سند"
                        aria-label="ویرایش سند" :disabled="rowData.isFinalized || finalizationBusy || editLoading || deletingId !== null"
                        @click="openEdit(rowData)"><i class="las la-edit" aria-hidden="true"></i></button>
                <button v-if="canDelete" class="btn users-table__role-action text-danger" type="button" title="حذف سند"
                        aria-label="حذف سند" :disabled="rowData.isFinalized || finalizationBusy || editLoading || deletingId !== null"
                        @click="removeDocument(rowData)"><span v-if="deletingId === ('goodsIssueId' in rowData ? rowData.goodsIssueId : rowData.id)"
                        class="spinner-border spinner-border-sm" aria-hidden="true"></span><i v-else class="las la-trash" aria-hidden="true"></i></button>
              </div>
            </template>
          </DataTable>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.finalization-toggle {
  color: var(--text-secondary);
  flex-shrink: 0;
  padding: 0;
}
.finalization-toggle svg { width: 20px; height: 20px; flex-shrink: 0; }
.finalization-toggle--approved { color: #28a745 !important; }
.finalization-toggle:disabled { opacity: 1; }
.goods-issues-page :deep(.inventory-toolbar__extra > .btn) {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  height: var(--toolbar-h, 2.1rem);
  white-space: nowrap;
}
.finalization-modal-button {
  width: auto;
  min-height: 2rem;
  padding: .3rem .65rem;
  font-size: .8rem;
  line-height: 1.5;
}
.goods-issue-exit-reason-chip {
  display: inline-block;
  max-width: 5rem;
  overflow: hidden;
  text-overflow: ellipsis;
  padding: .2rem .3rem;
  font-size: .75rem;
  line-height: 1.5;
  white-space: nowrap;
}
.goods-issues-page :deep(.goods-issue-exit-reason-column) {
  min-width: 0 !important;
  width: 1% !important;
  white-space: nowrap !important;
}
.goods-issues-page :deep(.goods-issue-location-column) {
  min-width: 0 !important;
  width: 220px !important;
  max-width: 220px !important;
  white-space: normal !important;
}
.goods-issue-location-text {
  display: block;
  max-width: 220px;
  overflow-wrap: anywhere;
  white-space: pre-wrap;
}
.goods-issue-print-loading {
  position: fixed;
  inset: 0;
  z-index: 100100;
  display: grid;
  place-items: center;
  background: rgba(0, 0, 0, .35);
  cursor: wait;
}
.goods-issue-print-loading__content {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 1rem;
  padding: 1.75rem 2rem;
  margin: 1rem;
  border-radius: .75rem;
  background: var(--surface, #fff);
  color: var(--text-primary, #222);
  box-shadow: 0 .5rem 2rem rgba(0, 0, 0, .15);
  text-align: center;
}
@media print {
  .goods-issue-print-loading { display: none; }
}
.goods-issues-page :deep(.inventory-table-container table.dataTable > thead > tr > th),
.goods-issues-page :deep(.inventory-table-container table.dataTable > tbody > tr > td) {
  padding-left: 4px !important;
  padding-right: 4px !important;
}
.goods-issues-page :deep(.dt-layout-table > div) {
  max-height: 50vh;
  overflow: auto !important;
  overscroll-behavior: contain;
  scrollbar-width: thin;
}
.import-errors { max-height: 20rem; overflow-y: auto; }
</style>
