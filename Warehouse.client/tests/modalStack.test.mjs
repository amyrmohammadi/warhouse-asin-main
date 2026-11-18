import assert from 'node:assert/strict'
import { test } from 'node:test'
import { readFile } from 'node:fs/promises'
import { createRequire } from 'node:module'

const require = createRequire(import.meta.url)
const ts = require('typescript')
const source = await readFile(new URL('../src/composables/useModalStack.ts', import.meta.url), 'utf8')
const { outputText } = ts.transpileModule(source, {
  compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 },
})
const module = { exports: {} }
new Function('require', 'module', 'exports', outputText)(require, module, module.exports)
const { useModalStack } = module.exports

test('the last opened modal and its backdrop stay above its parent regardless of component order', () => {
  const classes = new Set()
  const previousDocument = globalThis.document
  globalThis.document = { body: { classList: { add: name => classes.add(name), remove: name => classes.delete(name) } } }
  // The return picker is declared before the receipt form, but opens second.
  const picker = useModalStack()
  const receipt = useModalStack()
  const third = useModalStack()
  try {
    receipt.push()
    picker.push()
    assert.equal(picker.isTop.value, true)
    assert.ok(picker.zIndex.value > receipt.zIndex.value)
    assert.ok(picker.zIndex.value - 10 > receipt.zIndex.value)
    third.push()
    assert.ok(third.zIndex.value - 10 > picker.zIndex.value)
    third.remove()
    picker.remove()
    assert.equal(receipt.isTop.value, true)
    assert.equal(classes.has('modal-open'), true)
    picker.push()
    assert.ok(picker.zIndex.value - 10 > receipt.zIndex.value)
    picker.remove()
    receipt.remove()
    assert.equal(classes.has('modal-open'), false)
  } finally {
    third.remove()
    picker.remove()
    receipt.remove()
    globalThis.document = previousDocument
  }
})
