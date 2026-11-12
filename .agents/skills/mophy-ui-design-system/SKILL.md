---
name: mophy-ui-design-system
description: The Mophy (Bootstrap 4, Persian/RTL) admin template that supplies this app's look — where it lives, which files are actually loaded, the CSS token layer, light/dark theming, the class vocabulary used by real pages (shell, cards, buttons, badges, forms, modals, tables), fonts and icon sets, DataTables styling overrides, and the rules for extending it without editing vendor files.
whenToUse: Any styling, layout, spacing, colour, dark-mode, table, modal, form or icon work in the Vue client.
---

# Mophy design system

## What Mophy is here

A Bootstrap-4 admin template ("موفی"), Persian RTL variant, with IRANSansWeb fonts and six icon packs. Two copies:

- `92143_mophy (1)/xhtml/` — original template: ~70 demo pages (`index.html`, `page-login.html`, `table-datatable-basic.html`, `ui-card.html`, `ui-modal.html`, `form-element.html`, `ecom-invoice.html`), plus `css/style.css` (~1 MB), `js/`, `vendor/`, `icons/`, `webfonts/`. **Reference only — never edit, never load from here.**
- `Warehouse.client/public/mophy/` — served subset: `css/style.css`, `icons/*` (line-awesome, themify, simple-line, material-design-iconic, flaticon, avasta), `images/*`, `vendor/*` (animate, aos, metismenu, perfect-scrollbar), `webfonts/*` (IRANSansWeb Light/UltraLight/Medium/Bold + Regular).

What is actually loaded:
- `index.html` — `<html lang="fa" dir="rtl">`, favicon `/mophy/images/favicon.png`, **one** stylesheet `/mophy/css/style.css`.
- `src/main.ts` — DataTables Bootstrap-4 CSS, then `assets/main.css`, then `assets/style.css` (app CSS wins by order).
- Nothing else from Mophy: no jQuery, no `js/*`, no metismenu/perfect-scrollbar JS. The Vue app re-implements the shell behaviours.

## Token layer (the only place to add colours)

`src/assets/main.css` starts with `:root`:

```css
--primary:#2563eb; --primary-dark:#1e40af; --primary-light:#dbeafe;
--secondary:#475569; --secondary-light:#ccd5e0; --accent:#f59e0b;
--background:#f4f7fb; --surface:#ffffff;
--text-primary:#323333; --text-secondary:#64748b; --border-color:#ccd5e0;
--success:#16a34a; --warning:#f59e0b; --error:#dc2626; --info:#0284c7;
```

Dark theme is a token swap: `body[data-app-theme='dark']` → `--background:#0f172a; --surface:#1e293b; --border-color:#334155; --text-primary:#f1f5f9; --text-secondary:#94a3b8;` plus overrides for `.card`, `.modal-content`, `.header`, `.deznav`, `.form-control`, native `select option`, and the Persian date picker (`.vpd-*`).

Plumbing: `services/theme.ts` (`getStoredTheme`/`applyTheme`/`storeTheme`, key `vue-clean-architecture.theme`) sets `document.body.dataset.appTheme`; `DashboardLayout` mirrors it as `:data-app-theme`, keeps `data-theme-version="light"`, and toggles with the header `las la-moon / la-sun` button.

Rule: new colours go into the token block **and** its dark counterpart, never inline hex. Table zebra/hover use `--dt-stripe-odd`, `--dt-stripe-even`, `--dt-row-hover` (~line 1919, redefined for dark).

## Shell markup (match these classes)

`layouts/DashboardLayout.vue` renders Mophy's structure:

```
<main id="main-wrapper" class="dashboard-shell show" data-layout="vertical"
      :data-sidebar-style data-container="wide" :data-app-theme direction="rtl">
  .nav-header > a.brand-logo(img.logo-abbr/.logo-compact/.brand-title) ; .nav-control > .hamburger > .line×3
  .header > .header-content > nav.navbar > .navbar-collapse > .header-left / ul.navbar-nav.header-right
  aside.deznav > .deznav-scroll > ul.metismenu.sidebar-menu-vue > li / li.mm-active
  section.content-body > .container-fluid > [ page-titles, cards ] ; .footer
```

State classes on `<main>`: `menu-toggle`, `sidebar-mini-flyout`; `data-sidebar-style` drives the `[data-sidebar-style="full"][data-layout="vertical"]` overrides already in `main.css`.

## Page pattern (every real page)

```html
<div class="page-titles">
  <ol class="breadcrumb">
    <li class="breadcrumb-item"><RouterLink to="/dashboard">داشبورد</RouterLink></li>
    <li class="breadcrumb-item active"><span>عنوان صفحه</span></li>
  </ol>
</div>
<div class="card">
  <div class="card-header">
    <h4 class="card-title"><i class="las la-dolly-flatbed mr-1"></i> عنوان</h4>
    <div class="card-toolbar d-flex …">actions</div>
  </div>
  <div class="card-body">filters + table / form</div>
</div>
```

- Buttons: Bootstrap 4 `btn btn-primary|btn-outline-primary|btn-light|btn-sm|btn-icon`. Status chips: `badge light badge-info|badge-success|badge-danger` (see `InvoiceStatusChip.vue`).
- Forms: `form-group`, `form-control`, `custom-select`, `custom-control.custom-checkbox`; native `<select>` needs the explicit dark-theme rule (already present).
- Modals: use `components/BaseModal.vue` (emits `modal` / `modal-dialog.modal-*-centered` / `modal-content` / header / body / footer, with focus trap and Esc/backdrop guards). Don't hand-roll.
- Tabs, dropdowns, alerts, progress: reuse Bootstrap 4 classes from the `ui-*.html` demos; there are no JS plugins, so behaviour is Vue-driven.
- `.card-title` is ~22 px; `h1–h6`/`.card-title` are forced to `--text-primary` with a later `#2c82f1` accent rule — check which block you are in before trusting the colour.

## Tables

- Shared factory `utils/inventoryTable.ts` → `createInventoryTableOptions({ ajax, columns, order, emptyText, loadingText, zeroText, onDraw })`: `serverSide`, `processing`, `searching:false`, `pageLength:50`, `lengthMenu:[10,20,50,100,200,500]`, `pagingType:'full_numbers'`, responsive inline details (Bootstrap-4 renderer), custom `layout` (bottomStart = page length + info, bottomEnd = pagination), Persian `language`.
- Markup: `<DataTable class="display responsive nowrap table-striped table table-sm users-table inventory-data-table">`.
- Skin in `assets/style.css` + `main.css`: `.inventory-table-container .dt-layout-table`, `.inventory-data-table`, centered cells, `font-size:.7325rem`, header `iransans-medium`, sticky `<thead>` (`.dataTable thead th{position:sticky;top:0;background:#f0eaff;color:#392b59}`), separators via `::before` on `td + td`, zebra/hover from the `--dt-*` tokens, RTL details control kept on the left.
- Responsive column classes: `all`, `min-mobile-*`, `min-tablet-p`, `min-tablet-l`, `not-mobile`; helpers `text-center`, `text-bold`, `actions-cell`, `inventory-wide-column`, `inventory-date-column`, `inventory-quantity-cell`, `inventory-description-cell`, `data-table-row-number`.
- Page wrapper `inventory-data-page` scopes the dense inventory theme (all list pages use it).

## Typography & icons

- Fonts: `iransans-light` (body), `iransans-medium` (emphasis, table `<th>`), `iransans-bold`, `iransans-ulight`; `@font-face` lives in Mophy's `style.css` pointing at `/mophy/webfonts/`. Don't add fonts.
- Icons: **Line Awesome** only for UI (`<i class="las la-dolly-flatbed">`, `las la-moon`, `las la-sun`); themify/simple-line/material/flaticon exist for template illustrations.
- Direction: RTL default; numeric/code cells get `<span dir="ltr">`; prefer logical properties (`margin-inline-start`) in new CSS — older blocks use physical `right/left`, don't mix in one block.

## Responsive

Breakpoints in use: 1400/1401, 1200–1400, 991, 768, 767 (cluster in `main.css`). Sidebar becomes an overlay below 991 px (`menu-toggle`), header shrinks, tables switch to responsive inline details. Extend existing clusters; don't invent breakpoints.

## Rules of engagement

1. **Never edit** `Warehouse.client/public/mophy/` or `92143_mophy (1)/` — vendor assets.
2. App styling → `src/assets/main.css` (tokens, shell, dark theme) or `src/assets/style.css` (inventory tables, pickers); page-specific CSS → `src/styles/*.css` or a co-located/scoped `<style>` (`goods-receipt-form.css`, `goods-issue-form.css`).
3. Reuse existing Bootstrap-4 utilities (`d-flex`, `justify-content-between`, `mr-1`, `text-center`, `text-bold`) instead of new flex CSS; any new colour needs a light **and** dark entry, verified in both themes.
4. New screens: `page-titles` + `card` + `card-title` with a Line Awesome icon, Persian labels, verified <768 px and RTL (priority-hidden columns, stacked toolbar, `modal-dialog-centered` with scrolling body).
