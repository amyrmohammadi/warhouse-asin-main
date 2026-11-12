<script setup lang="ts">
import {ref} from 'vue'
import DatePicker from 'vue3-persian-datetime-picker'
import BaseModal from '@/components/BaseModal.vue'
import ConfirmDialog from '@/components/ConfirmDialog.vue'
import EntryItemsHeader from '@/components/EntryItemsHeader.vue'
import PersonSelect from '@/components/selectors/PersonSelect.vue'
import ProductSelect from '@/components/selectors/ProductSelect.vue'
import {entryFieldAttrs, focusEntryField} from '@/utils/entryFocus'
import type {DepartmentDocumentKind, DepartmentOptions} from '@/services/departmentDocuments'
import {useDepartmentDocumentForm, type DocumentConfirmOptions} from './useDepartmentDocumentForm'
import '@/styles/goods-receipt-modal.css'
import {GOODS_ISSUE_EXIT_REASON_OPTIONS} from "@/services/goodsIssues.ts";

const props = defineProps<{ kind: DepartmentDocumentKind; options: DepartmentOptions }>()
const emit = defineEmits<{ saved: [] }>()
const confirmDialog = ref<{
  ask: (options: DocumentConfirmOptions) => Promise<boolean>
} | null>(null)
const {
  settings,
  form,
  errors,
  open,
  editingId,
  saving,
  loading,
  loadingNumber,
  formError,
  canUpdate,
  canDelete,
  canSave,
  disabled,
  rows,
  mode,
  setMode,
  addRow,
  removeRow,
  hasContent,
  openCreate,
  openEdit,
  selectProduct,
  clearProduct,
  save,
  remove,
  removeDocument,
} = useDepartmentDocumentForm(props.kind,
  {
    confirm: options => confirmDialog.value?.ask(options) ?? Promise.resolve(false),
    onSaved: () => emit('saved')
  })
const formId = `department-${props.kind}-form`
defineExpose({openCreate, openEdit, removeDocument, loading})
</script>

<template>
  <ConfirmDialog ref="confirmDialog"/>
  <BaseModal v-model="open" size="xl" persistent :busy="saving" modal-class="goods-receipt-modal"
             :title="editingId ? `${canUpdate ? 'ویرایش' : 'مشاهده'} سند ${settings.singular}` : settings.createLabel">
    <form :id="formId" novalidate @submit.prevent="save">
      <div v-if="formError" class="alert alert-danger py-2" role="alert">{{ formError }}</div>
      <div class="row goods-receipt-header-fields">
        <div class="col-md-3 form-group">
          <label>تاریخ و ساعت <span class="text-danger">*</span></label>
          <DatePicker v-model="form.date" type="date" format="YYYY-MM-DDTHH:mm:ss"
                      :auto-submit="true"
                      display-format="jYYYY/jMM/jDD HH:mm" placeholder="تاریخ و ساعت را انتخاب کنید"
                      color="#2563eb"
                      :editable="true" :clearable="true" :disabled="disabled"
                      :class="{ 'is-invalid': errors.get('date') }" @input="errors.clear('date')"/>
          <small v-if="errors.get('date')" class="invalid-feedback d-block">{{
              errors.get('date')
            }}</small>
        </div>
        <div class="col-md-3 form-group">
          <label :for="`${formId}-number`">شماره سند (خودکار)</label>
          <input :id="`${formId}-number`" v-model="form.documentNumber" class="form-control" dir="ltr" readonly
                 :placeholder="loadingNumber ? 'در حال دریافت…' : '—'"/>
          <small v-if="errors.get('documentNumber')"
                 class="invalid-feedback d-block">{{ errors.get('documentNumber') }}</small>
        </div>
        <div class="col-md-3 form-group">
          <label :for="`${formId}-warehouse`">انبار <span class="text-danger">*</span></label>
          <select :id="`${formId}-warehouse`" v-model="form.warehouseId" class="form-control"
                  :disabled="disabled"
                  :class="{ 'is-invalid': errors.get('warehouseId') }"
                  @change="errors.clear('warehouseId')">
            <option value="">انتخاب انبار</option>
            <option v-for="warehouse in options.warehouses" :key="warehouse.id"
                    :value="warehouse.id">{{ warehouse.title }}
            </option>
          </select>
          <small v-if="errors.get('warehouseId')"
                 class="invalid-feedback d-block">{{ errors.get('warehouseId') }}</small>
        </div>
        <div class="col-md-3 form-group">
          <label :for="`${formId}-department`">واحد <span class="text-danger">*</span></label>
          <select :id="`${formId}-department`" v-model="form.departmentId" class="form-control"
                  :disabled="disabled"
                  :class="{ 'is-invalid': errors.get('departmentId') }"
                  @change="errors.clear('departmentId')">
            <option value="">انتخاب واحد</option>
            <option v-for="department in options.departments" :key="department.id"
                    :value="department.id">{{ department.title }}
            </option>
          </select>
          <small v-if="errors.get('departmentId')"
                 class="invalid-feedback d-block">{{ errors.get('departmentId') }}</small>
        </div>
        <div class="col-md-3 form-group">
          <PersonSelect :model-value="form.personId || null" :text="form.personText"
                        :options="options.people" :label="settings.personLabel"
                        :allow-create="false" :disabled="disabled" :error="errors.get('personId')"
                        placeholder="انتخاب شخص (اختیاری)"
                        @update:model-value="form.personId = $event ?? ''"
                        @update:text="form.personText = $event; errors.clear('personId')"
                        @clear="form.personId = ''; form.personText = ''; errors.clear('personId')"/>
        </div>
        <div class="col-md-6 form-group">
          <label :for="`${formId}-description`">توضیحات کلی</label>
          <textarea :id="`${formId}-description`" v-model="form.description" class="form-control"
                    rows="2" maxlength="1000" :disabled="disabled"
                    :class="{ 'is-invalid': errors.get('description') }"
                    @input="errors.clear('description')"></textarea>
          <small v-if="errors.get('description')"
                 class="invalid-feedback d-block">{{ errors.get('description') }}</small>
        </div>
      </div>
      <EntryItemsHeader title="کالاها و مقدار" :mode="mode" :disabled="disabled"
                        @update:mode="setMode" @add="addRow"/>
      <small v-if="errors.get('rows')" class="invalid-feedback d-block mb-2">{{
          errors.get('rows')
        }}</small>
      <div v-if="mode === 'list'" class="receipt-list-entry">
        <div class="receipt-list-table-scroll">
          <table class="receipt-list-table table-striped department-entry-table"
                 :aria-label="`اقلام ${settings.singular}`">
            <thead>
            <tr>
              <th class="receipt-list-row-number">#</th>
              <th class="receipt-list-product-cell">عنوان کالا
                <span class="text-danger">*</span></th>
              <th class="receipt-list-code-cell">کد کالا</th>
              <th class="receipt-list-unit-cell">واحد</th>
              <th class="receipt-list-quantity-cell">تعداد
                <span class="text-danger">*</span></th>

              <th class="goods-issue-list-reason-cell">علت خروج</th>

              <th class="receipt-list-request-cell">
                شماره اموال
              </th>
              <th class="receipt-list-description-cell">توضیحات</th>
              <th class="receipt-list-action-column" aria-label="عملیات"></th>
            </tr>
            </thead>
            <tbody>
            <tr v-for="(row, index) in rows" :key="row.key"
                :class="{ 'receipt-list-row--empty': !hasContent(row) }">
              <td class="receipt-list-row-number">{{ index + 1 }}</td>
              <td class="receipt-list-product-cell">
                <ProductSelect :model-value="row.productId" :text="row.productTitle" size="sm"
                               search-by="title" placeholder="" aria-label="عنوان کالا"
                               :disabled="disabled" :error="errors.getRow(row.key, 'product')"
                               v-bind="entryFieldAttrs(row.key, 'product')"
                               @update:model-value="row.productId = $event"
                               @update:text="row.productTitle = $event; errors.clearRow(row.key, 'product')"
                               @select="selectProduct(row, $event)" @clear="clearProduct(row)"
                               @enter="focusEntryField(row.key, 'quantity')"/>
              </td>
              <td class="receipt-list-code-cell">
                <ProductSelect :model-value="row.productId" :text="row.productCode"
                               size="sm" search-by="code" placeholder=""
                               aria-label="کد کالا" :disabled="disabled"
                               :error="errors.getRow(row.key, 'product')"
                               @update:model-value="row.productId = $event"
                               @update:text="row.productCode = $event"
                               @select="selectProduct(row, $event)" @clear="clearProduct(row)"
                               @enter="focusEntryField(row.key, 'quantity')"/>
              </td>
              <td class="receipt-list-unit-cell">
                <input :value="row.unitOfMeasureTitle"
                       class="form-control form-control-sm"
                       readonly tabindex="-1" aria-label="واحد کالا"/></td>
              <td class="receipt-list-quantity-cell">
                <input v-model="row.quantity" type="number" min="0.001"
                       step="0.001" inputmode="decimal"
                       class="form-control form-control-sm" aria-label="تعداد"
                       :disabled="disabled"
                       :class="{ 'is-invalid': errors.getRow(row.key, 'quantity') }"
                       v-bind="entryFieldAttrs(row.key, 'quantity')"
                       @input="errors.clearRow(row.key, 'quantity')"/>
                <small v-if="errors.getRow(row.key, 'quantity')"
                       class="invalid-feedback d-block receipt-cell-error">
                  {{ errors.getRow(row.key, 'quantity') }}</small>
              </td>

              <td class="goods-issue-list-reason-cell">
                <select v-model="row.reason" class="form-control form-control-sm"
                        aria-label="علت خروج" :disabled="saving">
                  <option v-for="option in GOODS_ISSUE_EXIT_REASON_OPTIONS" :key="option.value" :value="option.value">
                    {{ option.label }}
                  </option>
                </select>
              </td>

              <td class="receipt-list-request-cell">
                <input v-model="row.assetNumber"
                       class="form-control form-control-sm"
                       maxlength="100" aria-label="شماره اموال"
                       :disabled="disabled"/>
              </td>
              <td class="receipt-list-description-cell">
                <textarea v-model="row.description"
                          class="form-control form-control-sm receipt-list-description-input"
                          rows="1" maxlength="1000"
                          aria-label="توضیحات کالا" :disabled="disabled">

                </textarea>
              </td>
              <td class="receipt-list-action-column">
                <button type="button"
                        class="master-data-row-action receipt-remove-item"
                        title="حذف کالا" aria-label="حذف کالا"
                        :disabled="disabled" @click="removeRow(index)">
                  <i class="las la-trash" aria-hidden="true"></i>
                </button>
              </td>
            </tr>
            </tbody>
          </table>
        </div>
      </div>
      <template v-else>
        <div v-for="(row, index) in rows" :key="row.key" class="receipt-item-row">
          <div class="receipt-item-primary-row">
            <div class="form-group mb-0 receipt-product-field"><label>عنوان کالا <span
              class="text-danger">*</span></label>
              <ProductSelect :model-value="row.productId" :text="row.productTitle"
                             :disabled="disabled" :error="errors.getRow(row.key, 'product')"
                             aria-label="عنوان کالا" @update:model-value="row.productId = $event"
                             @update:text="row.productTitle = $event"
                             @select="selectProduct(row, $event)" @clear="clearProduct(row)"/>
            </div>
            <div class="form-group mb-0 receipt-code-field"><label>کد کالا</label><input
              :value="row.productCode" class="form-control" readonly aria-label="کد کالا"/></div>
            <div class="form-group mb-0 receipt-unit-field"><label>واحد</label><input
              :value="row.unitOfMeasureTitle" class="form-control" readonly aria-label="واحد کالا"/>
            </div>
            <div class="form-group mb-0"><label>تعداد <span
              class="text-danger">*</span></label><input v-model="row.quantity" class="form-control"
                                                         type="number" min="0.001" step="0.001"
                                                         aria-label="تعداد" :disabled="disabled"
                                                         :class="{ 'is-invalid': errors.getRow(row.key, 'quantity') }"/>
              <small v-if="errors.getRow(row.key, 'quantity')" class="invalid-feedback d-block">{{
                  errors.getRow(row.key, 'quantity')
                }}</small></div>
            <div class="form-group mb-0"><label>شماره اموال</label><input v-model="row.assetNumber"
                                                                          class="form-control"
                                                                          maxlength="100"
                                                                          :disabled="disabled"/>
            </div>
          </div>
          <div class="receipt-item-secondary-row">
            <div class="form-group mb-0 receipt-item-description"><label>توضیحات کالا</label><input
              v-model="row.description" class="form-control" maxlength="1000" :disabled="disabled"/>
            </div>
            <div class="receipt-item-actions">
              <button type="button" class="master-data-row-action receipt-remove-item"
                      :aria-label="`حذف ردیف ${index + 1}`" :disabled="disabled"
                      @click="removeRow(index)"><i class="las la-trash" aria-hidden="true"></i>
              </button>
            </div>
          </div>
        </div>
      </template>
    </form>
    <template #footer="{ close }">
      <button v-if="editingId && canDelete" type="button" class="btn btn-outline-danger px-4"
              :disabled="saving" @click="remove"><i class="las la-trash ml-1"
                                                    aria-hidden="true"></i>حذف سند
      </button>
      <button type="button" class="btn btn-light px-4" :disabled="saving" @click="close">انصراف
      </button>
      <button v-if="canSave" type="submit" :form="formId" class="btn btn-primary px-4"
              :disabled="saving"><span v-if="saving" class="spinner-border spinner-border-sm ml-1"
                                       aria-hidden="true"></span>{{
          editingId ? 'ذخیره تغییرات' : settings.createLabel
        }}
      </button>
    </template>
  </BaseModal>
</template>

<style scoped src="../../../styles/goods-receipt-form.css"></style>
<style scoped>
.department-entry-table {
  min-width: calc(var(--receipt-row-column-width) + var(--receipt-product-column-width) + var(--receipt-code-column-width) + var(--receipt-unit-column-width) + var(--receipt-quantity-column-width) + var(--receipt-request-column-width) + var(--receipt-description-column-width) + var(--receipt-action-column-width));
}
</style>
