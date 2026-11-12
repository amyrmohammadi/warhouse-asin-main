import { computed, reactive, ref, watch } from 'vue'
import { useEntryRows } from '@/composables/useEntryRows'
import { useFieldErrors } from '@/composables/useFieldErrors'
import { usePermissions } from '@/composables/usePermissions'
import { isAbortError, useRequestChannel } from '@/composables/useRequestChannel'
import { useUnauthorizedRedirect } from '@/composables/useUnauthorizedRedirect'
import {
  departmentDocumentConfig,
  getDepartmentDocument,
  getNextDepartmentDocumentNumber,
  saveDepartmentDocument,
  deleteDepartmentDocument,
  DepartmentDocumentsApiError,
  type DepartmentDocumentKind,
  type DepartmentDocument,
  type SaveDepartmentDocument,
  GoodsIssueExitReason
} from '@/services/departmentDocuments'
import type { Product } from '@/services/products'
import { toast } from '@/services/toast'
import { localDateTimeToIso, nowLocalDateTime, toLocalDateTime } from '@/utils/dateTime'
import { focusEntryField } from '@/utils/entryFocus'


export interface DepartmentFormRow {
  key: number; id: string | null; productId: string | null; productTitle: string; productCode: string
  reason: GoodsIssueExitReason | null;
  unitOfMeasureTitle: string; quantity: number | string; assetNumber: string; description: string
}
export interface DocumentConfirmOptions { title: string; text?: string; icon?: 'warning'; confirmButtonText?: string; cancelButtonText?: string }
export function useDepartmentDocumentForm(kind: DepartmentDocumentKind, deps: {
  confirm: (options: DocumentConfirmOptions) => Promise<boolean>; onSaved: () => void
}) {
  const settings = departmentDocumentConfig[kind]
  const { has } = usePermissions()
  const canCreate = has(`${settings.prefix}Create`), canUpdate = has(`${settings.prefix}Update`), canDelete = has(`${settings.prefix}Delete`)
  const { handleUnauthorized } = useUnauthorizedRedirect(settings.route)
  const channel = useRequestChannel()
  const numberChannel = useRequestChannel()
  const loadingNumber = ref(false)
  const open = ref(false), editingId = ref<string | null>(null), stamp = ref<string | null>(null)
  watch(open, value => { if (!value) { numberChannel.abort(); loadingNumber.value = false } })
  const saving = ref(false), loading = ref(false), formError = ref('')
  const errors = useFieldErrors()
  const form = reactive({ documentNumber: '', date: '', warehouseId: '', departmentId: '', personId: '', personText: '', description: '' })
  const hasContent = (row: DepartmentFormRow) => Boolean(row.productId || row.productTitle.trim() || row.productCode.trim() || row.quantity !== '' || row.assetNumber.trim() || row.description.trim())
  const entry = useEntryRows<DepartmentFormRow>({ minimumRows: 8, hasContent, create: key => ({
    key, id: null, productId: null, productTitle: '', productCode: '', unitOfMeasureTitle: '', quantity: '',reason:null, assetNumber: '', description: '',
  }) })
  const canSave = computed(() => editingId.value ? canUpdate : canCreate)
  const disabled = computed(() => saving.value || !canSave.value)
  function reset(): void {
    numberChannel.abort(); loadingNumber.value = false
    errors.clearAll(); formError.value = ''; editingId.value = null; stamp.value = null
    Object.assign(form, { documentNumber: '', date: nowLocalDateTime(), warehouseId: '', departmentId: '', personId: '', personText: '', description: '' })
    entry.reset()
  }
  function openCreate(): void {
    if (!canCreate || saving.value || loading.value) return
    reset(); open.value = true
    // شمارهٔ سند برای ثبت جدید به‌صورت خودکار از سرور دریافت و نمایش داده می‌شود.
    const controller = numberChannel.begin(); loadingNumber.value = true
    void (async () => {
      try {
        const number = await getNextDepartmentDocumentNumber(kind, controller.signal)
        if (numberChannel.isCurrent(controller) && open.value && !editingId.value) form.documentNumber = number
      } catch (error) {
        if (isAbortError(error) || !numberChannel.isCurrent(controller)) return
        if (!await handleUnauthorized(error)) toast.error(error instanceof Error ? error.message : 'دریافت شمارهٔ بعدی سند انجام نشد.')
      } finally {
        if (numberChannel.isCurrent(controller)) { numberChannel.end(controller); loadingNumber.value = false }
      }
    })()
  }
  async function  openEdit(id: string): Promise<void> {
    if (saving.value || loading.value) return
    const controller = channel.begin(); loading.value = true
    try {
      const document = await getDepartmentDocument(kind, id, controller.signal)
      if (!channel.isCurrent(controller)) return
      reset(); editingId.value = document.id; stamp.value = document.concurrencyStamp
      Object.assign(form,
        { documentNumber: document.documentNumber, date: toLocalDateTime(document.date), warehouseId: document.warehouseId,
        departmentId: document.departmentId, personId: document.personId ?? '', personText: document.personFullName ?? '', description: document.description ?? '' })
      entry.reset(document.items.map(item => Object.assign(entry.newRow(), item, { assetNumber: item.assetNumber ?? '', description: item.description ?? '' })))
      open.value = true
    } catch (error) { if (!isAbortError(error) && !await handleUnauthorized(error)) toast.error(error instanceof Error ? error.message : 'دریافت سند انجام نشد.') }
    finally { if (channel.isCurrent(controller)) { channel.end(controller); loading.value = false } }
  }
  function selectProduct(row: DepartmentFormRow, product: Product): void {
    Object.assign(row, { productId: product.id, productTitle: product.title, productCode: product.code, unitOfMeasureTitle: product.unitOfMeasureTitle })
    errors.clearRow(row.key, 'product'); errors.clearRow(row.key, 'quantity'); focusEntryField(row.key, 'quantity')
  }

  function clearProduct(row: DepartmentFormRow): void
  {
    row.productId = null;
    row.unitOfMeasureTitle = '';
    errors.clearRow(row.key, 'product')
  }

  function validate(): boolean {
    errors.clearAll()
    if (editingId.value && !form.documentNumber.trim()) errors.set('documentNumber', 'شماره سند وارد نشده است.')
    if (!form.date) errors.set('date', 'تاریخ را وارد کنید.')
    if (!form.warehouseId) errors.set('warehouseId', 'انبار را انتخاب کنید.')
    if (!form.departmentId) errors.set('departmentId', 'واحد را انتخاب کنید.')
    if (form.personText.trim() && !form.personId) errors.set('personId', 'شخص را از فهرست انتخاب یا کادر را پاک کنید.')
    const rows = entry.rowsForSubmission.value
    if (!rows.length || rows.length > 100) errors.set('rows', 'بین ۱ تا ۱۰۰ ردیف کالا ثبت کنید.')
    for (const row of rows) {
      if (!row.productId) errors.setRow(row.key, 'product', 'کالا را از فهرست انتخاب کنید.')
      const quantity = Number(row.quantity)
      if (row.quantity === '' || !Number.isFinite(quantity) || quantity <= 0 || quantity >= 1e15 || Math.abs(quantity * 1000 - Math.round(quantity * 1000)) >= 0.001)
        errors.setRow(row.key, 'quantity', 'تعداد مثبت با حداکثر ۳ رقم اعشار وارد کنید.')
    }
    return !errors.hasAny()
  }
  function showErrors(error: unknown): void {
    let applied = false
    if (error instanceof DepartmentDocumentsApiError) for (const [path, messages] of Object.entries(error.fieldErrors)) {
      const message = messages.find(Boolean); if (!message) continue
      const lower = path.toLowerCase(), match = lower.match(/items\[(\d+)]\.(.+)$/)
      if (match) {
        const row = entry.rowsForSubmission.value[Number(match[1])]
        const field = match[2].includes('product') ? 'product' : match[2].includes('quantity') ? 'quantity' : match[2].includes('asset') ? 'assetNumber' : 'description'
        if (row) { errors.setRow(row.key, field, message); applied = true }
      } else {
        const field = ['documentNumber', 'date', 'warehouseId', 'departmentId', 'description'].find(key => lower.endsWith(key.toLowerCase()))
          ?? (lower.includes('person') ? 'personId' : lower.endsWith('items') ? 'rows' : '')
        if (field) { errors.set(field, message); applied = true }
      }
    }
    formError.value = applied ? '' : error instanceof Error ? error.message : 'عملیات انجام نشد.'
  }
  async function save(): Promise<void> {
    if (saving.value || !canSave.value || !validate()) return
    saving.value = true; formError.value = ''
    const controller = channel.begin()
    try {
      const payload: SaveDepartmentDocument = { documentNumber: form.documentNumber.trim(), date: localDateTimeToIso(form.date),
        warehouseId: form.warehouseId, departmentId: form.departmentId, personId: form.personId || null, description: form.description.trim() || null,
        concurrencyStamp: stamp.value, items: entry.rowsForSubmission.value.map(row => ({ id: row.id, productId: row.productId!, quantity: Number(row.quantity),reason: row.reason ,assetNumber: row.assetNumber.trim() || null, description: row.description.trim() || null })) }
      await saveDepartmentDocument(kind, editingId.value, payload, controller.signal)
      toast.success(editingId.value ? 'تغییرات سند ذخیره شد.' : 'سند با موفقیت ثبت شد.'); open.value = false; deps.onSaved()
    } catch (error) { if (!isAbortError(error) && !await handleUnauthorized(error)) showErrors(error) }
    finally { if (channel.isCurrent(controller)) { channel.end(controller); saving.value = false } }
  }
  async function removeDocument(id: string, concurrencyStamp: string): Promise<void> {
    if (!canDelete || saving.value) return
    if (!await deps.confirm({ title: `حذف سند ${settings.singular}`, text: 'سند حذف و اثر آن بر موجودی انبار اصلاح می‌شود. ادامه می‌دهید؟', icon: 'warning', confirmButtonText: 'حذف', cancelButtonText: 'انصراف' })) return
    saving.value = true
    try { await deleteDepartmentDocument(kind, id, concurrencyStamp); if (editingId.value === id) open.value = false; toast.success('سند حذف شد.'); deps.onSaved() }
    catch (error) { if (!await handleUnauthorized(error)) { if (open.value) showErrors(error); else toast.error(error instanceof Error ? error.message : 'حذف انجام نشد.') } }
    finally { saving.value = false }
  }
  function remove(): void { if (editingId.value && stamp.value) void removeDocument(editingId.value, stamp.value) }
  return { settings, form, errors, open, editingId, saving, loading, loadingNumber, formError, canCreate, canUpdate, canDelete, canSave, disabled,
    ...entry, hasContent, openCreate, openEdit, selectProduct, clearProduct, save, remove, removeDocument }
}
