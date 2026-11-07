<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import BaseModal from '@/components/BaseModal.vue'
import ProductSelect from '@/components/selectors/ProductSelect.vue'
import { transferWarehouseStock, WarehouseStocksApiError, type StockWarehouse, type WarehouseTransferRequest } from '@/services/warehouseStocks'
import type { Product } from '@/services/products'
import { toast } from '@/services/toast'
import { useUnauthorizedRedirect } from '@/composables/useUnauthorizedRedirect'
import { formatPersianNumber } from '@/utils/dateTime'

const props = defineProps<{ warehouses: StockWarehouse[] }>()
const emit = defineEmits<{ saved: [sourceWarehouseId: string, destinationWarehouseId: string] }>()
const { handleUnauthorized } = useUnauthorizedRedirect('/dashboard/inventory/warehouses')
const visible = ref(false)
const saving = ref(false)
const error = ref('')
const source = ref('')
const destination = ref('')
const description = ref('')
const pendingRequest = ref<WarehouseTransferRequest | null>(null)
const locked = computed(() => saving.value || pendingRequest.value !== null)
let rowKey = 0
interface TransferRow { key: number; productId: string | null; title: string; code: string; unit: string; quantity: number | string }
const newRow = (): TransferRow => ({ key: ++rowKey, productId: null, title: '', code: '', unit: '', quantity: '' })
const rows = ref<TransferRow[]>([])
watch([source, destination, description, rows], () => {
  if (!pendingRequest.value) error.value = ''
}, { deep: true })

function open(sourceWarehouseId = ''): void {
  if (!pendingRequest.value) {
    source.value = sourceWarehouseId
    destination.value = ''
    description.value = ''
    rows.value = [newRow()]
    error.value = ''
  }
  visible.value = true
}
function selectProduct(row: TransferRow, product: Product): void {
  row.productId = product.id
  row.title = product.title
  row.code = product.code
  row.unit = product.unitOfMeasureTitle
}
function clearProduct(row: TransferRow): void { row.productId = null; row.code = ''; row.unit = '' }
function buildRequest(): WarehouseTransferRequest | null {
  if (!source.value || !destination.value) { error.value = 'انبار مبدأ و مقصد را انتخاب کنید.'; return null }
  if (source.value === destination.value) { error.value = 'انبار مبدأ و مقصد باید متفاوت باشند.'; return null }
  if (!rows.value.length || rows.value.length > 100) { error.value = 'بین ۱ تا ۱۰۰ ردیف کالا اضافه کنید.'; return null }
  for (const [index, row] of rows.value.entries()) {
    const quantity = Number(row.quantity)
    if (!row.productId || row.quantity === '' || !Number.isFinite(quantity) || quantity <= 0 || quantity >= 1e15
        || Math.abs(quantity * 1000 - Math.round(quantity * 1000)) >= 0.001) {
      error.value = `کالا و تعداد مثبت با حداکثر سه رقم اعشار را در ردیف ${formatPersianNumber(index + 1)} وارد کنید.`
      return null
    }
  }
  if (new Set(rows.value.map(row => row.productId)).size !== rows.value.length) {
    error.value = 'هر کالا را فقط یک‌بار در انتقال انتخاب کنید.'; return null
  }
  return { transferId: crypto.randomUUID(), sourceWarehouseId: source.value, destinationWarehouseId: destination.value,
    description: description.value.trim() || null,
    items: rows.value.map(row => ({ productId: row.productId!, quantity: Number(row.quantity) })) }
}
async function save(): Promise<void> {
  if (saving.value) return
  error.value = ''
  const request = pendingRequest.value ?? buildRequest()
  if (!request) return
  // Keep the exact request after an uncertain response so retrying cannot duplicate a transfer.
  pendingRequest.value = request
  saving.value = true
  try {
    const message = await transferWarehouseStock(request)
    pendingRequest.value = null
    visible.value = false
    toast.success(message)
    emit('saved', request.sourceWarehouseId, request.destinationWarehouseId)
  } catch (failure) {
    if (failure instanceof WarehouseStocksApiError && failure.status >= 400 && failure.status < 500 && failure.status !== 408)
      pendingRequest.value = null
    if (await handleUnauthorized(failure)) return
    error.value = failure instanceof Error ? failure.message : 'ثبت انتقال انجام نشد.'
    if (pendingRequest.value) error.value += ' برای بررسی نتیجه و تکمیل انتقال، دوباره «ثبت انتقال» را بزنید.'
  } finally { saving.value = false }
}
defineExpose({ open })
</script>

<template>
  <BaseModal v-model="visible" title="انتقال بین انبارها" size="xl" :busy="saving">
    <form id="warehouse-transfer-form" novalidate @submit.prevent="save">
      <div v-if="error" class="alert alert-danger" role="alert">{{ error }}</div>
      <div class="row">
        <div class="col-md-6 form-group">
          <label for="transfer-source">انبار مبدأ <span class="text-danger">*</span></label>
          <select id="transfer-source" v-model="source" class="form-control" :disabled="locked">
            <option value="">انتخاب انبار مبدأ</option>
            <option v-for="warehouse in warehouses" :key="warehouse.id" :value="warehouse.id">{{ warehouse.title }}</option>
          </select>
        </div>
        <div class="col-md-6 form-group">
          <label for="transfer-destination">انبار مقصد <span class="text-danger">*</span></label>
          <select id="transfer-destination" v-model="destination" class="form-control" :disabled="locked">
            <option value="">انتخاب انبار مقصد</option>
            <option v-for="warehouse in warehouses" :key="warehouse.id" :value="warehouse.id" :disabled="warehouse.id === source">{{ warehouse.title }}</option>
          </select>
        </div>
      </div>
      <div v-for="(row, index) in rows" :key="row.key" class="row align-items-end mb-3">
        <div class="col-md-5 form-group mb-md-0">
          <ProductSelect :model-value="row.productId" :text="row.title" :label="`کالای ردیف ${formatPersianNumber(index + 1)}`"
                         required :disabled="locked" placeholder="جستجو و انتخاب کالا"
                         @update:model-value="row.productId = $event; if (!$event) clearProduct(row)"
                         @update:text="row.title = $event" @select="selectProduct(row, $event)" @clear="clearProduct(row)" />
        </div>
        <div class="col-md-3 form-group mb-md-0">
          <small class="text-muted">کد / واحد</small>
          <div><span dir="ltr">{{ row.code || '—' }}</span> / {{ row.unit || '—' }}</div>
        </div>
        <div class="col-md-3 form-group mb-md-0">
          <label :for="`transfer-quantity-${row.key}`">تعداد <span class="text-danger">*</span></label>
          <input :id="`transfer-quantity-${row.key}`" v-model="row.quantity" type="number" min="0.001"
                 max="999999999999999.999" step="0.001" inputmode="decimal" class="form-control" :disabled="locked" />
        </div>
        <div class="col-md-1 mt-2 mt-md-0">
          <button type="button" class="btn btn-outline-danger btn-sm" :aria-label="`حذف ردیف ${formatPersianNumber(index + 1)}`"
                  :disabled="locked || rows.length === 1" @click="rows.splice(index, 1)"><i class="las la-trash" aria-hidden="true"></i></button>
        </div>
      </div>
      <button type="button" class="btn btn-outline-primary btn-sm mb-3" :disabled="locked || rows.length >= 100"
              @click="rows.push(newRow())"><i class="las la-plus ml-1" aria-hidden="true"></i>افزودن کالا</button>
      <div class="form-group mb-0">
        <label for="transfer-description">توضیحات انتقال</label>
        <textarea id="transfer-description" v-model="description" class="form-control" rows="2" maxlength="1000" :disabled="locked"></textarea>
      </div>
    </form>
    <template #footer>
      <button type="button" class="btn btn-light" :disabled="saving" @click="visible = false">بستن</button>
      <button type="submit" form="warehouse-transfer-form" class="btn btn-primary" :disabled="saving || warehouses.length < 2">
        <span v-if="saving" class="spinner-border spinner-border-sm ml-1" aria-hidden="true"></span>
        {{ saving ? 'در حال ثبت…' : 'ثبت انتقال' }}
      </button>
    </template>
  </BaseModal>
</template>
