<script setup lang="ts">
import { nextTick, ref } from 'vue'
import MasterDataCrudPage from '@/components/masterData/MasterDataCrudPage.vue'
import WarehouseTransferModal from '@/views/Inventory/warehouse-stocks/WarehouseTransferModal.vue'
import { usePermissions } from '@/composables/usePermissions'
import { useUnauthorizedRedirect } from '@/composables/useUnauthorizedRedirect'
import { getTransferWarehouses, type StockWarehouse } from '@/services/warehouseStocks'
import { toast } from '@/services/toast'

const { has } = usePermissions()
const canTransfer = has('WarehouseTransferManage')
const transferModal = ref<InstanceType<typeof WarehouseTransferModal> | null>(null)
const warehouses = ref<StockWarehouse[]>([])
const transferLoading = ref(false)
const { handleUnauthorized } = useUnauthorizedRedirect('/dashboard/master-data/warehouses')
async function openTransfer(): Promise<void> {
  if (transferLoading.value) return
  transferLoading.value = true
  try {
    warehouses.value = await getTransferWarehouses()
    if (warehouses.value.length < 2) { toast.error('برای انتقال، حداقل دو انبار تعریف کنید.'); return }
    await nextTick()
    transferModal.value?.open()
  } catch (error) {
    if (!await handleUnauthorized(error)) toast.error(error instanceof Error ? error.message : 'دریافت انبارها انجام نشد.')
  } finally { transferLoading.value = false }
}

defineOptions({ name: 'WarehousesView' })

const config = {
  basePath: '/endpoint/master-data/warehouses',
  routePath: '/dashboard/master-data/warehouses',
  singularLabel: 'انبار',
  pluralLabel: 'انبارها',
  pageDescription: 'تعریف و مدیریت انبارهای قابل استفاده در سامانه',
  icon: 'las la-warehouse',
  quickSearchPlaceholder: 'جستجو در عنوان و توضیحات...',
  fields: [
    {
      key: 'title',
      label: 'عنوان',
      placeholder: 'عنوان انبار را وارد کنید',
    },
    {
      key: 'description',
      label: 'توضیحات',
      placeholder: 'توضیحات انبار را وارد کنید',
      type: 'textarea' as const,
      sortable: false,
    },
  ],
}
</script>

<template>
  <MasterDataCrudPage :config="config">
    <template #header-actions>
      <button v-if="canTransfer" type="button" class="btn btn-outline-primary btn-sm" :disabled="transferLoading" @click="openTransfer">
        <i class="las la-exchange-alt ml-1" aria-hidden="true"></i>{{ transferLoading ? 'در حال دریافت…' : 'انتقال بین انبارها' }}
      </button>
    </template>
  </MasterDataCrudPage>
  <WarehouseTransferModal v-if="canTransfer" ref="transferModal" :warehouses="warehouses" />
</template>
