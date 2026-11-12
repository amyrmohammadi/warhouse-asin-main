import { expireSession, getSession, type ApiResult } from '@/services/auth'

export type DepartmentDocumentKind = 'deliveries' | 'receipts'
export const departmentDocumentConfig = {
  deliveries: { basePath: '/endpoint/inventory/department-deliveries', route: '/dashboard/inventory/department-deliveries',
    title: 'تحویل کالا به واحدها', singular: 'تحویل به واحد', createLabel: 'ثبت تحویل به واحد',
    personLabel: 'تحویل‌گیرنده', prefix: 'DepartmentDeliveries', icon: 'las la-people-carry',
    description: 'ثبت اسناد تحویل کالا از انبار به واحدها' },
  receipts: { basePath: '/endpoint/inventory/department-receipts', route: '/dashboard/inventory/department-receipts',
    title: 'برگشت کالا از واحدها', singular: 'برگشت از واحد', createLabel: 'ثبت برگشت از واحد',
    personLabel: 'تحویل‌دهنده', prefix: 'DepartmentReceipts', icon: 'las la-undo-alt',
    description: 'ثبت اسناد برگشت کالا از واحدها به انبار' },
} as const
export interface DepartmentItem {
  id: string;
  productId: string;
  productTitle: string;
  productCode: string;
  unitOfMeasureTitle: string
  quantity: number;
  reason:GoodsIssueExitReason;
  assetNumber: string | null;
  description: string | null
}
export interface DepartmentDocument {
  id: string;
  concurrencyStamp: string;
  documentNumber: string;
  date: string
  warehouseId: string;
  warehouseTitle: string;
  departmentId: string;
  departmentTitle: string
  personId: string | null;
  personFullName: string | null;
  description: string | null;
  items: DepartmentItem[]
}
export interface DepartmentItemRow extends DepartmentItem {
  documentId: string;
  concurrencyStamp: string;
  documentNumber: string;
  date: string
  warehouseId: string;
  warehouseTitle: string;
  departmentId: string;
  departmentTitle: string
  personId: string | null;
  personFullName: string | null;
  documentDescription: string | null
}
export interface DepartmentList<T>
{
  items: T[];
  totalCount: number;
  filteredCount: number;
  pageNumber: number;
  pageSize: number
}
export interface DepartmentOptions {
  warehouses: Array<{ id: string; title: string }>;
  departments: Array<{ id: string; title: string }>
  people: Array<{ id: string;
    fullName: string;
    phoneNumber: string }>;
  reasons: Array<{ value: GoodsIssueExitReason; label: string }>
}
export interface DepartmentMetrics
{
  todayDocumentCount: number;
  todayItemCount: number;
  createdDocumentCount: number;
  createdItemCount: number
}
export interface SaveDepartmentDocument {
  documentNumber: string;
  date: string;
  warehouseId: string;
  departmentId: string;
  personId: string | null
  description: string | null;
  concurrencyStamp: string | null
  items: Array<
    {
      id: string | null;
      productId: string;
    quantity: number;
    reason:GoodsIssueExitReason |null;
    assetNumber: string | null;
    description: string | null }>
}
export interface DepartmentListParameters {
  pageNumber?: number;
  pageSize?: number;
  search?: string;
  sortBy?: string;
  sortDescending?: boolean
  warehouseId?: string;
  departmentId?: string;
  personId?: string;
  dateFrom?: string;
  dateTo?: string;
  signal?: AbortSignal;
  reason?:GoodsIssueExitReason;
}
export class DepartmentDocumentsApiError extends Error {
  constructor(message: string, public readonly status: number, public readonly fieldErrors: Record<string, string[]> = {}) { super(message) }
}
interface RawDepartmentDocument extends DepartmentDocument {
  receiverPersonId?: string | null; receiverPersonFullName?: string | null
  delivererPersonId?: string | null; delivererPersonFullName?: string | null
}
function normalize(document: RawDepartmentDocument): DepartmentDocument {
  return { ...document, personId: document.receiverPersonId ?? document.delivererPersonId ?? null,
    personFullName: document.receiverPersonFullName ?? document.delivererPersonFullName ?? null }
}
async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const session = getSession()
  if (!session?.accessToken) throw new DepartmentDocumentsApiError('نشست شما منقضی شده است.', 401)
  let response: Response
  try { response = await fetch(path, { ...init, headers: { ...init.headers, Authorization: `Bearer ${session.accessToken}` } }) }
  catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new DepartmentDocumentsApiError('ارتباط با سرور برقرار نشد. دوباره تلاش کنید.', 0)
  }
  if (response.status === 401) expireSession()
  let payload: (ApiResult<T> & { errors?: Record<string, string[]>; detail?: string; title?: string }) | null = null
  try { payload = await response.json() } catch { /* Report a status-specific fallback. */ }
  if (!response.ok || !payload?.isSuccess) throw new DepartmentDocumentsApiError(
    payload?.messages?.find(Boolean) ?? Object.values(payload?.errors ?? {}).flat().find(Boolean) ?? payload?.detail ?? payload?.title
      ?? (response.status === 403 ? 'مجوز انجام این عملیات را ندارید.' : 'عملیات انجام نشد.'), response.status, payload?.errors)
  return payload.data as T
}
export async function getDepartmentDocuments(kind: DepartmentDocumentKind, mode: 'items' | 'documents', parameters: DepartmentListParameters) {
  const query = new URLSearchParams()
  for (const [key, value] of Object.entries(parameters)) {
    if (key === 'signal' || value === undefined || value === '') continue
    query.set(key === 'personId' ? (kind === 'deliveries' ? 'receiverPersonId' : 'delivererPersonId') : key, String(value))
  }
  const result = await request<DepartmentList<RawDepartmentDocument | DepartmentItemRow>>(
    `${departmentDocumentConfig[kind].basePath}${mode === 'items' ? '/items' : ''}?${query}`, { signal: parameters.signal })
  return { ...result, items: mode === 'documents' ? result.items.map(item => normalize(item as RawDepartmentDocument)) : result.items }
}
export function getDepartmentOptions(kind: DepartmentDocumentKind, signal?: AbortSignal) {
  return request<DepartmentOptions>(`${departmentDocumentConfig[kind].basePath}/options`, { signal })
}
export function getNextDepartmentDocumentNumber(kind: DepartmentDocumentKind, signal?: AbortSignal): Promise<string> {
  return request<string>(`${departmentDocumentConfig[kind].basePath}/next-number`, { signal, cache: 'no-store' })
}
export function getDepartmentMetrics(kind: DepartmentDocumentKind, signal?: AbortSignal) {
  return request<DepartmentMetrics>(`${departmentDocumentConfig[kind].basePath}/metrics`, { signal })
}
export async function getDepartmentDocument(kind: DepartmentDocumentKind, id: string, signal?: AbortSignal) {
  return normalize(await request<RawDepartmentDocument>(`${departmentDocumentConfig[kind].basePath}/${encodeURIComponent(id)}`, { signal }))
}
export async function saveDepartmentDocument(kind: DepartmentDocumentKind, id: string | null, body: SaveDepartmentDocument, signal?: AbortSignal) {
  return normalize(await request<RawDepartmentDocument>(`${departmentDocumentConfig[kind].basePath}${id ? `/${encodeURIComponent(id)}` : ''}`,
    { method: id ? 'PUT' : 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body), signal }))
}
export function deleteDepartmentDocument(kind: DepartmentDocumentKind, id: string, concurrencyStamp: string, signal?: AbortSignal) {
  return request<null>(`${departmentDocumentConfig[kind].basePath}/${encodeURIComponent(id)}?concurrencyStamp=${encodeURIComponent(concurrencyStamp)}`,
    { method: 'DELETE', signal })
}


export enum GoodsIssueExitReason {
  Sample = 1,
  Purchase = 2,
  Sale = 3,
  Services = 4,
  Consignment = 5,
  Repair = 6,
  Other = 7,
  Charge = 8,
  NotApproved = 9,
}

export const goodsIssueExitReasonLabels: Record<GoodsIssueExitReason, string> = {
  [GoodsIssueExitReason.Sample]: 'نمونه',
  [GoodsIssueExitReason.Purchase]: 'خرید',
  [GoodsIssueExitReason.Sale]: 'فروش',
  [GoodsIssueExitReason.Services]: 'خدمات',
  [GoodsIssueExitReason.Consignment]: 'امانی',
  [GoodsIssueExitReason.Repair]: 'تعمیر',
  [GoodsIssueExitReason.Other]: 'سایر',
  [GoodsIssueExitReason.Charge]: 'شارژ',
  [GoodsIssueExitReason.NotApproved]: 'تأیید نشده',
}

export const goodsIssueExitReasonLabels2: Record<string, string> = {
  Sample: 'نمونه',
  Purchase: 'خرید',
  Sale: 'فروش',
  Services: 'خدمات',
  Consignment: 'امانی',
  Repair: 'تعمیر',
  Other: 'سایر',
  Charge: 'شارژ',
  NotApproved: 'تأیید نشده',
}

export function getExitReasonLabel(value: GoodsIssueExitReason | null | undefined): string {
  if (value == null) return ''
  return goodsIssueExitReasonLabels[value] ?? ''
}

export function getExitReasonLabel2(value: string | null | undefined): string {
  if (value == null) return ''
  return goodsIssueExitReasonLabels2[value] ?? ''
}

