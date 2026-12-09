import type { ColumnsConfig, Config } from 'datatables.net'
import DataTablesCore from 'datatables.net-bs4'
export const responsiveDetailsColumn: ColumnsConfig = {
  data: null, name: 'responsiveDetails', title: '<span class="sr-only">نمایش جزئیات</span>',
  className: 'control dtr-control text-center', defaultContent: '', render: () => '<button type="button" class="table-details-toggle" title="نمایش یا بستن اطلاعات بیشتر" aria-label="نمایش یا بستن اطلاعات بیشتر"><i class="las la-angle-down" aria-hidden="true"></i></button>',
  orderable: false, searchable: false, width: '56px',
}
export function responsiveTableDetails(): Config['responsive'] {
  return { details: { type: 'column', target: -1, renderer: DataTablesCore.Responsive.renderer.listHiddenNodes() } }
}

/** Keep only two identifying columns visible on phones, across every list. */
export function mobileTableColumns(columns: ColumnsConfig[]): ColumnsConfig[] {
  const candidates = columns.filter(column => !['actions', 'rowNumber', 'responsiveDetails'].includes(String(column.name ?? '')))
  const always = candidates.filter(column => String(column.className ?? '').split(/\s+/).includes('all'))
  const primary = new Set((always.length ? always : candidates).slice(0, 2))
  return columns.map(column => {
    if (column.name === 'responsiveDetails') return column
    const classes = String(column.className ?? '').split(/\s+/).filter(name => name && name !== 'all')
    if (primary.has(column)) {
      return { ...column, className: [...classes.filter(name => !/^(min|max|not)-/.test(name)), 'all'].join(' ') }
    }
    if (!classes.some(name => /^(min|max|not)-/.test(name))) classes.push('min-tablet-p')
    return { ...column, className: classes.join(' ') }
  })
}
