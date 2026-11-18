<script setup lang="ts">
import { ref } from 'vue'
import DatePicker from 'vue3-persian-datetime-picker'

import BaseModal from '@/components/BaseModal.vue'
import ConfirmDialog from '@/components/ConfirmDialog.vue'
import EntryItemsHeader from '@/components/EntryItemsHeader.vue'
import PersonSelect, { type PersonSelectOption } from '@/components/selectors/PersonSelect.vue'
import ProductSelect from '@/components/selectors/ProductSelect.vue'
import SupplierSelect from '@/components/selectors/SupplierSelect.vue'
import UnitSelect from '@/components/selectors/UnitSelect.vue'
import type { UnitOfMeasure } from '@/services/unitsOfMeasure'
import { entryFieldAttrs } from '@/utils/entryFocus'
import { formatPersianNumber } from '@/utils/dateTime'

import { useGoodsReceiptForm, type ConfirmOptions } from './useGoodsReceiptForm'
import type { WarehouseOption } from './useGoodsReceiptOptions'

defineProps<{
  people: PersonSelectOption[]
  warehouses: WarehouseOption[]
  units: UnitOfMeasure[]
}>()
const emit = defineEmits<{ saved: [reason: 'created' | 'updated' | 'deleted'] }>()

const confirmDialog = ref<{ ask: (options: ConfirmOptions) => Promise<boolean> } | null>(null)

const {
  issuePickerOpen, issueCandidates, issuePickerTitle, chooseIssueItem, selectIssueRow,
  permissions, open, editingId, saving, formError, form, errors, rows, mode, hasLockedItems,
  setMode, addRow, removeRow, itemHasContent, isNewDeliverer, isNewProduct, isNewSupplier, hasInvoiceNumber,
  rowError, clearRowError, openCreate, openEdit, close, save, remove,
  selectProduct, onProductText, clearProduct, onUnitText, onInvoiceStatusChange,
  advanceFromProductTitle, advanceFromProductCode, advanceFromUnit,
} = useGoodsReceiptForm({
  confirm: options => confirmDialog.value?.ask(options) ?? Promise.resolve(false),
  onSaved: reason => emit('saved', reason),
})
const { canInitialEntry, canManageInvoice, canManageReceipt, canManageMasterData, canCreateProducts,
  canReadWarehouse, canReadInvoiceStatus, canReadCounterparty, canReadInvoiceNumber, canReadReceiptNumber, canEditWarehouse } = permissions

const productNotFoundText = canCreateProducts
  ? 'کالایی پیدا نشد؛ اطلاعات کالای جدید را تکمیل کنید.'
  : 'کالایی پیدا نشد؛ مجوز افزودن کالای جدید را ندارید.'

defineExpose({ openCreate, openEdit })
</script>

<template>
  <ConfirmDialog ref="confirmDialog" />

  <BaseModal :model-value="issuePickerOpen" :title="issuePickerTitle" size="lg"
             @update:model-value="value => { if (!value) chooseIssueItem(null) }">
    <p>ردیفی را که کالا از آن برگشت خورده انتخاب کنید.</p>
    <div class="table-responsive">
      <table class="table table-sm table-striped">
        <thead><tr><th>ردیف خروج</th><th>مقدار خروج</th><th>شماره اموال</th><th>واحد تحویل‌گیرنده</th><th>توضیحات</th><th>انتخاب</th></tr></thead>
        <tbody>
          <tr v-for="candidate in issueCandidates" :key="candidate.id">
            <td>{{ formatPersianNumber(candidate.rowNumber) }}</td>
            <td>{{ formatPersianNumber(candidate.quantity) }}</td>
            <td>{{ candidate.assetNumber || '—' }}</td>
            <td>{{ candidate.deliveringUnit || '—' }}</td>
            <td>{{ candidate.description || '—' }}</td>
            <td><button type="button" class="btn btn-primary btn-sm" @click="chooseIssueItem(candidate.id)">انتخاب</button></td>
          </tr>
        </tbody>
      </table>
    </div>
    <template #footer><button type="button" class="btn btn-light" @click="chooseIssueItem(null)">انصراف</button></template>
  </BaseModal>

  <BaseModal v-model="open" size="xl" persistent :busy="saving" modal-class="goods-receipt-modal"
             :title="editingId ? 'ویرایش ورود کالا' : 'ثبت ورود کالا'">
    <form id="goods-receipt-form" novalidate @submit.prevent="save">
      <div v-if="formError" class="alert alert-danger py-2">{{ formError }}</div>
      <div v-if="hasLockedItems" class="alert alert-info py-2">
        اقلام فاکتور ارسال‌شده به مالی قفل هستند. سایر اقلام قابل ویرایش‌اند؛ تاریخ ورود تا باز شدن فاکتور ثابت می‌ماند.
      </div>

      <div class="row goods-receipt-header-fields">
        <div class="col-md-3 form-group">
          <label>تاریخ و ساعت ورود <span class="text-danger">*</span></label>
          <DatePicker v-model="form.enteredAtLocal" type="date" format="YYYY-MM-DDTHH:mm:ss"
                      :auto-submit="true"
                      display-format="jYYYY/jMM/jDD HH:mm" placeholder="تاریخ و ساعت را انتخاب کنید"
                      color="#2563eb" :editable="true" :clearable="true" :disabled="saving || hasLockedItems"
                      :class="{ 'is-invalid': errors.get('enteredAtLocal') }"
                      @input="errors.clear('enteredAtLocal')" />
          <small v-if="errors.get('enteredAtLocal')" class="invalid-feedback d-block">{{ errors.get('enteredAtLocal') }}</small>
        </div>
        <div class="col-md-3 form-group">
          <label>شماره صفحه <span class="text-danger">*</span></label>
          <input v-model="form.pageNumber" class="form-control" :class="{ 'is-invalid': errors.get('pageNumber') }"
                 type="text" maxlength="100" :disabled="saving" @input="errors.clear('pageNumber')" />
          <small v-if="errors.get('pageNumber')" class="invalid-feedback d-block">{{ errors.get('pageNumber') }}</small>
        </div>
        <div class="col-md-3 form-group">
          <PersonSelect :model-value="form.delivererId || null" :text="form.delivererText" :options="people"
                        label="تحویل‌دهنده" placeholder="تایپ یا انتخاب تحویل‌دهنده" :disabled="saving"
                        :allow-create="canManageMasterData" :error="errors.get('deliverer')" required
                        @update:model-value="form.delivererId = $event ?? ''"
                        @update:text="form.delivererText = $event; errors.clear('deliverer')"
                        @select="errors.clear('deliverer')" @clear="errors.clear('deliverer')" />
          <small v-if="isNewDeliverer()" class="receipt-new-master-data"
                 :class="{ 'receipt-new-master-data--denied': !canManageMasterData }">
            <i :class="canManageMasterData ? 'las la-plus-circle' : 'las la-exclamation-circle'" aria-hidden="true"></i>
            {{ canManageMasterData ? 'تحویل‌دهنده جدید هنگام ثبت اضافه می‌شود.' : 'مجوز افزودن تحویل‌دهنده جدید را ندارید؛ از فهرست انتخاب کنید.' }}
          </small>
        </div>
        <div class="col-md-6 form-group">
          <label>توضیحات</label>
          <textarea v-model="form.description" class="form-control" :class="{ 'is-invalid': errors.get('description') }"
                    rows="2" maxlength="1000" :disabled="saving" @input="errors.clear('description')"></textarea>
          <small v-if="errors.get('description')" class="invalid-feedback d-block">{{ errors.get('description') }}</small>
        </div>
      </div>

      <EntryItemsHeader title="کالاها و مقدار" :mode="mode" :disabled="saving" @update:mode="setMode" @add="addRow" />
      <small v-if="errors.get('rows')" class="invalid-feedback d-block mb-2">{{ errors.get('rows') }}</small>

      <!-- ───────────── حالت جدولی ───────────── -->
      <div v-if="mode === 'list'" class="receipt-list-entry">
        <div class="receipt-list-table-scroll">
          <table class="receipt-list-table table-striped" aria-label="ثبت لیستی کالاها">
            <thead>
              <tr>
                <th class="receipt-list-row-number">#</th>
                <th class="receipt-list-product-cell">عنوان کالا <span class="text-danger">*</span></th>
                <th class="receipt-list-code-cell">کد کالا <span class="text-danger">*</span></th>
                <th class="receipt-list-unit-cell">واحد <span class="text-danger">*</span></th>
                <th class="receipt-list-quantity-cell">مقدار <span class="text-danger">*</span></th>
                <th v-if="canReadWarehouse" class="receipt-list-warehouse-cell">انبار <span class="text-danger">*</span></th>
                <th v-if="canReadInvoiceStatus" class="receipt-list-invoice-status-cell">فاکتور</th>
                <th v-if="canReadInvoiceNumber" class="receipt-list-invoice-number-cell">شماره فاکتور</th>
                <th v-if="canReadCounterparty" class="receipt-list-supplier-cell">طرف حساب</th>
                <th v-if="canReadReceiptNumber" class="receipt-list-receipt-number-cell">شماره رسید</th>
                <th class="receipt-list-issue-number-cell">شماره خروج</th>
                <th class="receipt-list-request-cell">شماره درخواست</th>
                <th class="receipt-list-description-cell">توضیحات کالا</th>
                <th class="receipt-list-action-column" aria-label="عملیات"></th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="(item, index) in rows" :key="item.key"
                  :class="{ 'receipt-list-row--empty': !itemHasContent(item), 'receipt-list-row--new-product': isNewProduct(item) }">
                <td class="receipt-list-row-number"><i v-if="item.isLocked" class="las la-lock" title="فاکتور ارسال یا تأیید شده در مالی"></i>{{ index + 1 }}</td>

                <td class="receipt-list-product-cell">
                  <ProductSelect :model-value="item.productId" :text="item.productText" size="sm" search-by="title"
                                 placeholder="" aria-label="عنوان کالا" :not-found-text="productNotFoundText"
                                 :error="rowError(item, 'product')" error-class="receipt-list-cell-error" :disabled="saving || item.isLocked"
                                 @update:model-value="item.productId = $event"
                                 @update:text="onProductText(item, 'title', $event)"
                                 @select="selectProduct(item, $event)" @clear="clearProduct(item, 'title')"
                                 @enter="advanceFromProductTitle(item)" />
                  <small v-if="isNewProduct(item) && !canCreateProducts && !rowError(item, 'product')"
                         class="receipt-list-cell-note receipt-new-master-data--denied">بدون مجوز افزودن</small>
                </td>

                <td class="receipt-list-code-cell">
                  <ProductSelect :model-value="item.productId" :text="item.productCode" size="sm" search-by="code"
                                 placeholder="" aria-label="کد کالا" :not-found-text="productNotFoundText"
                                 :error="rowError(item, 'code')" error-class="receipt-list-cell-error" :disabled="saving || item.isLocked"
                                 v-bind="entryFieldAttrs(item.key, 'code')"
                                 @update:model-value="item.productId = $event"
                                 @update:text="onProductText(item, 'code', $event)"
                                 @select="selectProduct(item, $event)" @clear="clearProduct(item, 'code')"
                                 @enter="advanceFromProductCode(item)" />
                </td>

                <td class="receipt-list-unit-cell">
                  <UnitSelect :model-value="item.unitOfMeasureId" :text="item.unitOfMeasureTitle" :units="units"
                              size="sm" borderless aria-label="واحد اندازه‌گیری" :readonly="Boolean(item.productId)"
                              :disabled="saving || item.isLocked" :error="rowError(item, 'unit')"
                              v-bind="entryFieldAttrs(item.key, 'unit')"
                              @update:model-value="item.unitOfMeasureId = $event"
                              @update:text="onUnitText(item, $event)" @enter="advanceFromUnit(item)" />
                  <small v-if="rowError(item, 'unit')" class="invalid-feedback d-block receipt-list-cell-error">{{ rowError(item, 'unit') }}</small>
                  <small v-else-if="!item.productId && item.unitOfMeasureTitle.trim() && !item.unitOfMeasureId"
                         class="receipt-list-cell-note receipt-new-master-data--denied">واحد نامعتبر</small>
                </td>

                <td class="receipt-list-quantity-cell">
                  <input v-model.number="item.quantity" class="form-control form-control-sm"
                         :class="{ 'is-invalid': rowError(item, 'quantity') }" type="number" step="any" inputmode="decimal"
                         aria-label="مقدار" :disabled="saving || item.isLocked" v-bind="entryFieldAttrs(item.key, 'quantity')"
                         @input="clearRowError(item, 'quantity')" />
                  <small v-if="rowError(item, 'quantity')" class="invalid-feedback d-block receipt-list-cell-error">{{ rowError(item, 'quantity') }}</small>
                </td>

                <td v-if="canReadWarehouse" class="receipt-list-warehouse-cell">
                  <select v-model="item.warehouseId" class="form-control form-control-sm"
                          :class="{ 'is-invalid': rowError(item, 'warehouse') }" aria-label="انبار" aria-required="true"
                          :disabled="saving || item.isLocked || (item.persisted ? !canEditWarehouse : !canInitialEntry)" @change="clearRowError(item, 'warehouse')">
                    <option value="" aria-label="بدون انتخاب"></option>
                    <option v-for="warehouse in warehouses" :key="warehouse.id" :value="warehouse.id">{{ warehouse.title }}</option>
                  </select>
                  <small v-if="rowError(item, 'warehouse')" class="invalid-feedback d-block receipt-list-cell-error">{{ rowError(item, 'warehouse') }}</small>
                </td>

                <td v-if="canReadInvoiceStatus" class="receipt-list-invoice-status-cell">
                  <select v-model="item.invoiceStatus" class="form-control form-control-sm" aria-label="وضعیت فاکتور"
                          :disabled="saving || item.isLocked || !canManageInvoice" @change="onInvoiceStatusChange(item)">
                    <option :value="null" aria-label="بدون انتخاب"></option>
                    <option value="DoesNotHave">ندارد</option>
                    <option value="HasInvoice">دارد</option>
                  </select>
                </td>

                <td v-if="canReadInvoiceNumber" class="receipt-list-invoice-number-cell">
                  <input v-model="item.invoiceNumber" class="form-control form-control-sm"
                         :class="{ 'is-invalid': rowError(item, 'invoiceNumber') }" type="text" maxlength="100"
                         aria-label="شماره فاکتور" :disabled="saving || item.isLocked || !canManageInvoice || !hasInvoiceNumber(item)"
                         @input="clearRowError(item, 'invoiceNumber')" />
                  <small v-if="rowError(item, 'invoiceNumber')" class="invalid-feedback d-block receipt-list-cell-error">{{ rowError(item, 'invoiceNumber') }}</small>
                </td>

                <td v-if="canReadCounterparty" class="receipt-list-supplier-cell">
                  <SupplierSelect :model-value="item.supplierId || null" :text="item.supplierText" size="sm" placeholder="‌"
                                  :error="rowError(item, 'supplier')" error-class="receipt-list-cell-error"
                                  :disabled="saving || item.isLocked || !canManageInvoice" allow-create
                                  @update:model-value="item.supplierId = $event ?? ''"
                                  @update:text="item.supplierText = $event; clearRowError(item, 'supplier')"
                                  @clear="clearRowError(item, 'supplier')" />
                  <small v-if="isNewSupplier(item) && !canManageMasterData"
                         class="receipt-list-cell-note receipt-new-master-data--denied">بدون مجوز افزودن</small>
                </td>

                <td v-if="canReadReceiptNumber" class="receipt-list-receipt-number-cell">
                  <input v-model="item.receiptNumber" class="form-control form-control-sm" type="text" maxlength="100"
                         aria-label="شماره رسید" :disabled="saving || item.isLocked" :readonly="!canManageReceipt" />
                </td>

                <td class="receipt-list-issue-number-cell">
                  <input v-model="item.issueNumber" class="form-control form-control-sm" type="text" maxlength="100"
                         aria-label="شماره خروج" :disabled="saving || item.isLocked || !canInitialEntry"
                         :class="{ 'is-invalid': rowError(item, 'issueNumber') }" @input="item.goodsIssueItemId = null; clearRowError(item, 'issueNumber')" />
                  <small v-if="rowError(item, 'issueNumber')" class="invalid-feedback d-block receipt-list-cell-error">{{ rowError(item, 'issueNumber') }}</small>
                  <button v-if="item.issueNumber.trim() && canInitialEntry && !item.isLocked" type="button" class="btn btn-outline-primary btn-sm receipt-issue-picker-action"
                          :title="item.goodsIssueItemId ? 'تغییر ردیف برگشت' : 'انتخاب ردیف برگشت'"
                          :aria-label="item.goodsIssueItemId ? 'تغییر ردیف برگشت' : 'انتخاب ردیف برگشت'"
                          :disabled="saving" @click="selectIssueRow(item)"><i class="las la-exchange-alt" aria-hidden="true"></i></button>
                </td>

                <td class="receipt-list-request-cell">
                  <input v-model="item.requestNumber" class="form-control form-control-sm"
                         :class="{ 'is-invalid': rowError(item, 'requestNumber') }" type="text" maxlength="100"
                         aria-label="شماره درخواست" :disabled="saving || item.isLocked" @input="clearRowError(item, 'requestNumber')" />
                  <small v-if="rowError(item, 'requestNumber')" class="invalid-feedback d-block receipt-list-cell-error">{{ rowError(item, 'requestNumber') }}</small>
                </td>

                <td class="receipt-list-description-cell">
                  <textarea v-model="item.description" class="form-control form-control-sm receipt-list-description-input"
                            :class="{ 'is-invalid': rowError(item, 'description') }" rows="1" maxlength="1000"
                            aria-label="توضیحات کالا" :disabled="saving || item.isLocked" @input="clearRowError(item, 'description')"></textarea>
                  <small v-if="rowError(item, 'description')" class="invalid-feedback d-block receipt-list-cell-error">{{ rowError(item, 'description') }}</small>
                </td>

                <td class="receipt-list-action-column">
                  <button class="master-data-row-action receipt-remove-item" type="button" title="پاک‌کردن ردیف"
                          aria-label="پاک‌کردن ردیف" :disabled="saving || item.isLocked" @click="removeRow(index)">
                    <i class="las la-trash"></i>
                  </button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <!-- ───────────── حالت کارتی ───────────── -->
      <template v-else>
        <div v-for="(item, index) in rows" :key="item.key" class="receipt-item-row"
             :class="{ 'receipt-item-row--new-product': isNewProduct(item) }">
          <div class="receipt-item-primary-row">
            <div class="form-group mb-0 receipt-product-field">
              <label>عنوان کالا <span class="text-danger">*</span></label>
              <ProductSelect :model-value="item.productId" :text="item.productText" search-by="title"
                             placeholder="تایپ یا انتخاب کالا" aria-label="عنوان کالا" :not-found-text="productNotFoundText"
                             :error="rowError(item, 'product')" :disabled="saving || item.isLocked"
                             @update:model-value="item.productId = $event"
                             @update:text="onProductText(item, 'title', $event)" @select="selectProduct(item, $event)"
                             @clear="clearProduct(item, 'title')" @enter="advanceFromProductTitle(item)" />
            </div>
            <div class="form-group mb-0 receipt-code-field">
              <label>کد کالا <span v-if="!item.productId" class="text-danger">*</span></label>
              <ProductSelect :model-value="item.productId" :text="item.productCode" search-by="code"
                             placeholder="انتخاب کد" aria-label="کد کالا" :not-found-text="productNotFoundText"
                             :error="rowError(item, 'code')" :disabled="saving || item.isLocked" v-bind="entryFieldAttrs(item.key, 'code')"
                             @update:model-value="item.productId = $event"
                             @update:text="onProductText(item, 'code', $event)" @select="selectProduct(item, $event)"
                             @clear="clearProduct(item, 'code')" @enter="advanceFromProductCode(item)" />
            </div>
            <div class="form-group mb-0 receipt-unit-field">
              <label>واحد <span v-if="!item.productId" class="text-danger">*</span></label>
              <UnitSelect :model-value="item.unitOfMeasureId" :text="item.unitOfMeasureTitle" :units="units"
                          placeholder="انتخاب واحد" :readonly="Boolean(item.productId)" :disabled="saving || item.isLocked"
                          :error="rowError(item, 'unit')"
                          v-bind="entryFieldAttrs(item.key, 'unit')"
                          @update:model-value="item.unitOfMeasureId = $event" @update:text="onUnitText(item, $event)"
                          @enter="advanceFromUnit(item)" />
              <small v-if="rowError(item, 'unit')" class="invalid-feedback d-block">{{ rowError(item, 'unit') }}</small>
              <small v-else-if="!item.productId && item.unitOfMeasureTitle.trim() && !item.unitOfMeasureId"
                     class="receipt-new-master-data receipt-new-master-data--denied">
                واحد جدید قابل افزودن نیست؛ از فهرست واحدهای موجود انتخاب کنید.
              </small>
            </div>
            <div class="form-group mb-0 receipt-quantity-field">
              <label>مقدار <span class="text-danger">*</span></label>
              <input v-model.number="item.quantity" class="form-control" :class="{ 'is-invalid': rowError(item, 'quantity') }"
                     type="number" step="any" inputmode="decimal" :disabled="saving || item.isLocked"
                     v-bind="entryFieldAttrs(item.key, 'quantity')" @input="clearRowError(item, 'quantity')" />
              <small v-if="rowError(item, 'quantity')" class="invalid-feedback d-block">{{ rowError(item, 'quantity') }}</small>
            </div>
            <div class="form-group mb-0 receipt-contract-field">
              <label>شماره درخواست</label>
              <input v-model="item.requestNumber" class="form-control" :class="{ 'is-invalid': rowError(item, 'requestNumber') }"
                     type="text" maxlength="100" :disabled="saving || item.isLocked" @input="clearRowError(item, 'requestNumber')" />
              <small v-if="rowError(item, 'requestNumber')" class="invalid-feedback d-block">{{ rowError(item, 'requestNumber') }}</small>
            </div>
          </div>

          <div class="receipt-item-details-row">
            <div v-if="canReadWarehouse" class="form-group mb-0">
              <label>انبار <span class="text-danger">*</span></label>
              <select v-model="item.warehouseId" class="form-control" :class="{ 'is-invalid': rowError(item, 'warehouse') }" aria-required="true"
                      :disabled="saving || item.isLocked || (item.persisted ? !canEditWarehouse : !canInitialEntry)" @change="clearRowError(item, 'warehouse')">
                <option value="" aria-label="بدون انتخاب"></option>
                <option v-for="warehouse in warehouses" :key="warehouse.id" :value="warehouse.id">{{ warehouse.title }}</option>
              </select>
              <small v-if="rowError(item, 'warehouse')" class="invalid-feedback d-block">{{ rowError(item, 'warehouse') }}</small>
            </div>
            <div v-if="canReadInvoiceStatus" class="form-group mb-0">
              <label>وضعیت فاکتور</label>
              <select v-model="item.invoiceStatus" class="form-control" :disabled="saving || item.isLocked || !canManageInvoice"
                      @change="onInvoiceStatusChange(item)">
                <option :value="null" aria-label="بدون انتخاب"></option>
                <option value="DoesNotHave">ندارد</option>
                <option value="HasInvoice">دارد</option>
              </select>
            </div>
            <div v-if="canReadInvoiceNumber" class="form-group mb-0">
              <label>شماره فاکتور <span v-if="hasInvoiceNumber(item)" class="text-danger">*</span></label>
              <input v-model="item.invoiceNumber" class="form-control" :class="{ 'is-invalid': rowError(item, 'invoiceNumber') }"
                     type="text" maxlength="100" :disabled="saving || item.isLocked || !canManageInvoice || !hasInvoiceNumber(item)"
                     @input="clearRowError(item, 'invoiceNumber')" />
              <small v-if="rowError(item, 'invoiceNumber')" class="invalid-feedback d-block">{{ rowError(item, 'invoiceNumber') }}</small>
            </div>
            <div v-if="canReadCounterparty" class="form-group mb-0">
              <label>طرف حساب</label>
              <SupplierSelect :model-value="item.supplierId || null" :text="item.supplierText"
                              placeholder="تایپ یا انتخاب تأمین‌کننده" :error="rowError(item, 'supplier')"
                              :disabled="saving || item.isLocked || !canManageInvoice" allow-create
                              @update:model-value="item.supplierId = $event ?? ''" @update:text="item.supplierText = $event"
                              @clear="clearRowError(item, 'supplier')" />
            </div>
            <div v-if="canReadReceiptNumber" class="form-group mb-0">
              <label>شماره رسید</label>
              <input v-model="item.receiptNumber" class="form-control" type="text" maxlength="100"
                     :disabled="saving || item.isLocked" :readonly="!canManageReceipt" />
            </div>
            <div class="form-group mb-0">
              <label>شماره خروج</label>
              <input v-model="item.issueNumber" class="form-control" type="text" maxlength="100"
                     :disabled="saving || item.isLocked || !canInitialEntry" :class="{ 'is-invalid': rowError(item, 'issueNumber') }"
                     @input="item.goodsIssueItemId = null; clearRowError(item, 'issueNumber')" />
              <small v-if="rowError(item, 'issueNumber')" class="invalid-feedback d-block">{{ rowError(item, 'issueNumber') }}</small>
              <button v-if="item.issueNumber.trim() && canInitialEntry && !item.isLocked" type="button" class="btn btn-outline-primary btn-sm receipt-issue-picker-action"
                      :title="item.goodsIssueItemId ? 'تغییر ردیف برگشت' : 'انتخاب ردیف برگشت'"
                      :aria-label="item.goodsIssueItemId ? 'تغییر ردیف برگشت' : 'انتخاب ردیف برگشت'"
                      :disabled="saving" @click="selectIssueRow(item)"><i class="las la-exchange-alt" aria-hidden="true"></i></button>
            </div>
          </div>

          <small v-if="isNewProduct(item) && !canCreateProducts"
                 class="receipt-new-master-data receipt-new-master-data--denied receipt-new-product-message">
            <i class="las la-exclamation-circle" aria-hidden="true"></i>
            مجوز افزودن کالای جدید را ندارید؛ از فهرست انتخاب کنید.
          </small>

          <div class="receipt-item-secondary-row">
            <div class="form-group mb-0 receipt-item-description">
              <label>توضیحات کالا</label>
              <input v-model="item.description" class="form-control" :class="{ 'is-invalid': rowError(item, 'description') }"
                     type="text" maxlength="1000" :disabled="saving || item.isLocked" @input="clearRowError(item, 'description')" />
              <small v-if="rowError(item, 'description')" class="invalid-feedback d-block">{{ rowError(item, 'description') }}</small>
            </div>
            <div class="receipt-item-actions">
              <button class="master-data-row-action receipt-remove-item" type="button" title="حذف کالا" aria-label="حذف کالا"
                      :disabled="saving || item.isLocked || rows.length === 1" @click="removeRow(index)">
                <i class="las la-trash"></i>
              </button>
            </div>
          </div>
        </div>
      </template>
    </form>

    <template #footer="{ close: requestClose }">
      <div v-if="formError" class="text-danger mr-auto" role="alert">{{ formError }}</div>
      <button v-if="editingId && canInitialEntry" class="btn btn-outline-danger px-4" type="button" :disabled="saving || hasLockedItems" @click="remove">
        <i class="las la-trash ml-1" aria-hidden="true"></i>حذف ورودی
      </button>
      <button class="btn btn-light px-4" type="button" :disabled="saving" @click="requestClose">انصراف</button>
      <button class="btn btn-primary px-4" type="submit" form="goods-receipt-form" :disabled="saving">
        <span v-if="saving" class="spinner-border spinner-border-sm ml-1" aria-hidden="true"></span>
        {{ editingId ? 'ذخیره تغییرات' : 'ثبت ورود کالا' }}
      </button>
    </template>
  </BaseModal>
</template>

<!-- اندازهٔ مودال: BaseModal ریشهٔ scoped ندارد، پس این بلوک عمداً scoped نیست -->
<style src="../../../styles/goods-receipt-modal.css"></style>

<style scoped src="../../../styles/goods-receipt-form.css"></style>
