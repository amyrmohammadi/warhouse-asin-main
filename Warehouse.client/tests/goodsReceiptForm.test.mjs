import assert from 'node:assert/strict'
import { after, test } from 'node:test'
import { fileURLToPath } from 'node:url'
import { createServer } from 'vite'

// Load the actual composable and Vue state; replace only browser/API boundaries.
const state = { saved: [], notifications: [], failure: null, candidates: [] }
globalThis.__receiptFormTest = state
const mocks = {
  '@/composables/usePermissions': 'export const usePermissions = () => ({ has: () => true })',
  '@/composables/useUnauthorizedRedirect': 'export const useUnauthorizedRedirect = () => ({ handleUnauthorized: async () => false })',
  '@/utils/entryFocus': 'export const focusEntryField = () => {}',
  '@/services/toast': `export const toast = {
    error: message => globalThis.__receiptFormTest.notifications.push(message), success: () => {}
  }`,
  '@/services/goodsReceipts': `
    export class GoodsReceiptsApiError extends Error {
      constructor(message, status, fieldErrors = {}) { super(message); this.status = status; this.fieldErrors = fieldErrors }
    }
    export async function createGoodsReceipt(payload) {
      const state = globalThis.__receiptFormTest
      if (state.failure) throw state.failure
      state.saved.push(payload)
    }
    export const updateGoodsReceipt = (_, payload) => createGoodsReceipt(payload)
    export const getReturnableGoodsIssueItems = async () => globalThis.__receiptFormTest.candidates
    export const deleteGoodsReceipt = async () => {}
    export const getGoodsReceipt = async () => {}
  `,
}
const server = await createServer({
  configFile: false,
  root: fileURLToPath(new URL('..', import.meta.url)),
  resolve: { alias: [
    ...Object.keys(mocks).map(id => ({ find: id, replacement: `\0receipt-test:${id}` })),
    { find: '@', replacement: fileURLToPath(new URL('../src', import.meta.url)) },
  ] },
  optimizeDeps: { noDiscovery: true, include: [] },
  server: { middlewareMode: true, hmr: false, watch: null },
  plugins: [{
    name: 'receipt-form-test-boundaries', enforce: 'pre',
    resolveId(id) {
      if (id.startsWith('\0receipt-test:')) return id
      if (id in mocks) return `\0receipt-test:${id}`
    },
    load(id) { if (id.startsWith('\0receipt-test:')) return mocks[id.slice('\0receipt-test:'.length)] },
  }],
})
after(async () => { await server.close(); delete globalThis.__receiptFormTest })
const { useGoodsReceiptForm } = await server.ssrLoadModule('/src/views/Inventory/goods-receipts/useGoodsReceiptForm.ts')
const { GoodsReceiptsApiError } = await server.ssrLoadModule('@/services/goodsReceipts')

function validForm() {
  Object.assign(state, { saved: [], notifications: [], failure: null, candidates: [] })
  const form = useGoodsReceiptForm({ confirm: async () => true, onSaved: () => {} })
  form.openCreate()
  Object.assign(form.form, { pageNumber: '1', delivererId: 'person', delivererText: 'تحویل‌دهنده' })
  Object.assign(form.rows.value[0], { productId: 'product', productText: 'کالا', productCode: '123', quantity: 2, warehouseId: 'warehouse' })
  return form
}

test('a quantity typed then cleared in a spare row does not block saving', async () => {
  const form = validForm()
  form.rows.value[1].quantity = ''
  await form.save()
  assert.equal(state.saved.length, 1)
  assert.equal(state.saved[0].items.length, 1)
  assert.equal(form.open.value, false)
})

for (const mode of ['list', 'cards']) {
  test(`a missing warehouse blocks submission in ${mode} mode until selected`, async () => {
    const form = validForm()
    form.setMode(mode)
    const item = form.rows.value[0]
    item.warehouseId = ''
    await form.save()
    assert.equal(state.saved.length, 0)
    assert.equal(form.open.value, true)
    assert.equal(form.rowError(item, 'warehouse'), 'انبار را انتخاب کنید.')
    assert.match(form.formError.value, /ردیف 1:/)
    item.warehouseId = 'warehouse'
    await form.save()
    assert.equal(state.saved.length, 1)
    assert.equal(state.saved[0].items[0].warehouseId, 'warehouse')
  })
}

test('invalid rows show their row number and reason without calling the API', async () => {
  const form = validForm()
  form.rows.value[0].quantity = 0
  await form.save()
  assert.equal(state.saved.length, 0)
  assert.match(form.formError.value, /ردیف 1:/)
  assert.equal(state.notifications[0], form.formError.value)
})

test('server field errors remain visible as a general message and beside the field', async () => {
  const form = validForm()
  state.failure = new GoodsReceiptsApiError('شماره خروج معتبر نیست.', 400, { 'items[0].issueNumber': ['شماره خروج معتبر نیست.'] })
  await form.save()
  assert.equal(form.formError.value, state.failure.message)
  assert.equal(form.rowError(form.rows.value[0], 'issueNumber'), state.failure.message)
  assert.equal(state.notifications[0], state.failure.message)
  assert.equal(form.saving.value, false)
})

test('saving waits for the chosen return row and submits its id', async () => {
  const form = validForm()
  form.rows.value[0].issueNumber = '99/1'
  state.candidates = [{ id: 'issue-row-1' }, { id: 'issue-row-2' }]
  const saving = form.save()
  await new Promise(resolve => setImmediate(resolve))
  assert.equal(form.issuePickerOpen.value, true)
  assert.equal(state.saved.length, 0)
  form.chooseIssueItem('issue-row-2')
  await saving
  assert.equal(state.saved[0].items[0].goodsIssueItemId, 'issue-row-2')
  assert.equal(form.saving.value, false)
})

test('cancelling the return picker leaves an explanation and permits another save', async () => {
  const form = validForm()
  form.rows.value[0].issueNumber = '99/1'
  state.candidates = [{ id: 'one' }, { id: 'two' }]
  const saving = form.save()
  await new Promise(resolve => setImmediate(resolve))
  form.chooseIssueItem(null)
  await saving
  assert.equal(state.saved.length, 0)
  assert.ok(form.formError.value)
  assert.equal(form.saving.value, false)
})

test('the change-return-row action opens the picker even when there is only one matching row', async () => {
  const form = validForm()
  const item = form.rows.value[0]
  Object.assign(item, { issueNumber: '99/1', goodsIssueItemId: 'one' })
  state.candidates = [{ id: 'one' }]
  const selection = form.selectIssueRow(item)
  await new Promise(resolve => setImmediate(resolve))
  assert.equal(form.issuePickerOpen.value, true)
  assert.equal(item.goodsIssueItemId, 'one')
  form.chooseIssueItem(null)
  await selection
  assert.equal(item.goodsIssueItemId, 'one')
  assert.equal(form.saving.value, false)
})

test('the change-return-row action replaces the selected row', async () => {
  const form = validForm()
  const item = form.rows.value[0]
  Object.assign(item, { issueNumber: '99/1', goodsIssueItemId: 'one' })
  state.candidates = [{ id: 'one' }, { id: 'two' }]
  const selection = form.selectIssueRow(item)
  await new Promise(resolve => setImmediate(resolve))
  assert.equal(form.issuePickerOpen.value, true)
  form.chooseIssueItem('two')
  await selection
  assert.equal(item.goodsIssueItemId, 'two')
  assert.equal(form.saving.value, false)
})
