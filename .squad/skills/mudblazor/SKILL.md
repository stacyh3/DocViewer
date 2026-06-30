---
name: "mudblazor"
description: "How this project installs, configures, and builds UI with MudBlazor in Blazor Server. Covers installation, layout, trees, server-side DataGrid, dialogs, theming, revision-compare UI, and enterprise UX best practices."
domain: "ui, blazor, mudblazor"
confidence: "medium"
source: "earned"
tools:
---

## Context

This project's UI is built with **MudBlazor** on **Blazor Server (.NET 10, interactive server render mode)**. Use this skill before writing or reviewing any Razor/MudBlazor component. It is the team's living record of UI conventions — update it (and bump `confidence`) whenever a pattern is confirmed in real work.

Canonical UX reference: `docs/MudBlazor UI & UX Best Practices Guide.md`.

Primary UI surfaces:
1. **BOM hierarchy** — editable tree of parts/sub-assemblies (`MudTreeView`). ~200 parts / 216 revisions.
2. **Line/detail grids** — flat views of BOM line attributes; `bom_item` has ~7,775 rows → **must use `ServerData`**.
3. **Add/edit dialogs** — create parts, sub-assemblies, set quantity/uom/cost (`MudDialog` + `MudForm`).
4. **Revision compare** — side-by-side / merged diff of two `bom_revision`s with color-independent add/remove/change/move styling.

Five core principles: **Performance First · Progressive Disclosure · Responsive by Default · Fast Feedback · Accessibility First**.

## Patterns

### Installation & registration (Blazor Server)
1. `dotnet add src/Bom.Web package MudBlazor`
2. `builder.Services.AddMudServices();` in `Program.cs`
3. `<link href="_content/MudBlazor/MudBlazor.min.css" rel="stylesheet" />` + Roboto font link in `App.razor <head>`. Remove default Bootstrap/site css.
4. `<script src="_content/MudBlazor/MudBlazor.min.js"></script>` before `</body>` in `App.razor`.
5. `@using MudBlazor` in `_Imports.razor`.
6. Providers **once** in `MainLayout.razor`: `<MudThemeProvider />` `<MudPopoverProvider />` `<MudDialogProvider />` `<MudSnackbarProvider />`.

### Layout & master-detail
- App shell: `MudLayout` + `MudAppBar` + `MudDrawer`. Page content in `MudMainContent` > `MudContainer`.
- **Prefer master-detail over repeated dialogs:** tree/grid on the left, selected-item detail panel on the right. Mirrors Azure Portal / Outlook.
  - BOM: tree on left, part detail + line items on right. Selected line opens inline edit or a single dialog.
- For secondary content use `<MudDrawer />` rather than stacking dialogs.

### Hierarchy (BOM tree)
- `MudTreeView<T>` with typed item model. Bind `Items`, supply `ItemTemplate`.
- Load children lazily for deep trees; assemble the full model server-side (Parker owns that service).
- Row actions (add child, edit, delete) via `MudIconButton` inside item template.
- Always design empty, loading, and error states — not just the happy path.

### DataGrid for large datasets
**Performance tier by record count:**

| Records | Approach |
|---------|----------|
| < 1,000 | Client-side OK (`Items=`) |
| 1,000 – 50,000 | `ServerData=` with server pagination / sort / filter |
| 50,000+ | `ServerData=` **+ `Virtualize="true"`** |

`bom_item` has ~7,775 rows → always use `ServerData`.

- `ServerData="LoadBomItems"` delegate returns `GridData<T>` with `TotalItems`.
- Push **all** filtering, sorting, and pagination into the EF/Dapper query — never `.ToListAsync()` then filter in memory.
- DB projection: `.Select(...)` only required columns; apply `.Where(...)` and `.OrderBy(...)` before `.Skip(page * size).Take(size)`.
- Enable `Filterable` and `SortMode="SortMode.Multiple"`. Column resizing/hiding recommended; persist user prefs where practical.

### Global search & debouncing
- Provide a primary search box at the top of list pages; advanced filters behind an expansion panel or drawer.
- Debounce to avoid server round-trips on every keypress:
  ```razor
  <MudTextField @bind-Value="_search" Placeholder="Search parts…"
                DebounceInterval="300" OnDebounceIntervalElapsed="Reload" />
  ```
- Typical debounce: 250–500 ms. Fire on `OnDebounceIntervalElapsed`, not on every `ValueChanged`.

### Dialogs, forms & progressive disclosure
- Open with `IDialogService`. Wrap inputs in `<MudForm @ref="_form">` — call `_form.Validate()` before submit.
- Return typed result: `DialogResult.Ok(model)`.
- Use inline validation (`Validation="@(v => ...)"`); don't dump all errors only on Save click.
- For multi-stage create workflows (e.g. new part → assign to assembly → review) prefer `<MudStepper />`.
- Keep dialogs single-purpose. Never nest dialogs more than one level deep — use a drawer for secondary content.

### Revision compare UI
- Backend (Parker) delivers a structured changeset: added / removed / changed / moved. Never re-query and diff in markup.
- **Color + icon + label — never color alone** (colorblind-safe):

  | Change | Color | Icon | Label |
  |--------|-------|------|-------|
  | Added | Success (green) | `Icons.Material.Filled.Add` | Added |
  | Removed | Error (red) | `Icons.Material.Filled.Remove` | Removed |
  | Changed | Warning (amber) | `Icons.Material.Filled.Edit` | Changed |
  | Moved | Info (blue) | `Icons.Material.Filled.SwapVert` | Moved |

- Provide a "show unchanged rows" toggle to reduce noise for large revision diffs.

### Loading states — skeletons over spinners
- **Prefer `<MudSkeleton />`** to show layout shape while data loads.
- Use `<MudProgressCircular />` only for short indeterminate operations (< ~1 s expected).
- Never show a blank page. Pattern: `_loading ? <skeleton rows> : <data grid>`.

### Notifications — snackbars vs dialogs
- **Snackbar for outcomes** (non-blocking): save success, delete success, background sync errors.
  ```csharp
  Snackbar.Add("BOM item saved", Severity.Success);
  ```
- **Dialog for decisions**: destructive or irreversible actions (delete part, archive revision, overwrite revision).
- Never open a dialog just to say "Record saved."

### Editing patterns — inline vs dialog
| Pattern | Use when |
|---------|----------|
| Inline `EditMode` in DataGrid | Bulk / spreadsheet data: BOM line qty, cost, UoM |
| `MudDialog` | Complex entity create/edit: full Part or Sub-assembly record |

### Responsive design
- Use `MudGrid` / `MudItem` with breakpoint props (`xs`, `sm`, `md`, `lg`, `xl`).
- Use `<MudHidden Breakpoint="Breakpoint.SmAndDown">` to hide/show elements per viewport.
- Desktop: DataGrid. Mobile: `<MudCard />` list. Do not shrink wide tables onto phones.
- BOM app is desktop-primary; still verify tablet layouts don't break.

### Accessibility & dark mode
- Every interactive element reachable by Tab. Preserve visible focus indicators.
- Color-independent communication (see revision compare table above — applies everywhere in the UI).
- Dark mode: define separate `MudTheme` palettes for light and dark; never invert colors. Verify contrast in both.
- Keyboard shortcuts for power users: `Ctrl+S` save, `N` new item, `/` search focus, `Ctrl+K` command palette.

### Thin components
- Components inject services, call async methods, render — no business or diff logic in markup.
- Define `MudTheme` once in layout; never inline palette overrides in individual components.

### Architecture reference
```
MudLayout
 ├─ BOM Tree (MudTreeView, lazy children, server-assembled)
 ├─ DataGrid pages (MudDataGrid, ServerData, virtualize ≥ 50 k rows)
 ├─ Detail / Edit (right-panel drawer or single MudDialog)
 ├─ Revision Compare (structured diff from service layer)
 ├─ MudTheme (one instance, light + dark palettes)
 └─ Providers once in MainLayout (ThemeProvider, Popover, Dialog, Snackbar)
```

## Examples

```csharp
// Program.cs
builder.Services.AddMudServices();
```

```razor
@* MainLayout.razor — providers added once *@
<MudThemeProvider Theme="@_theme" />
<MudPopoverProvider />
<MudDialogProvider />
<MudSnackbarProvider />
```

```razor
@* BOM tree item with actions *@
<MudTreeView Items="@_nodes" T="BomNode">
  <ItemTemplate>
    <MudTreeViewItem Value="@context.Value" Text="@context.Value.PartNumber">
      <MudIconButton Icon="@Icons.Material.Filled.Add" Size="Size.Small"
                     OnClick="@(() => AddChild(context.Value))" />
    </MudTreeViewItem>
  </ItemTemplate>
</MudTreeView>
```

```razor
@* BOM items grid — server-side (7,775 rows) *@
<MudDataGrid T="BomItemRow" ServerData="LoadBomItems"
             Filterable="true" SortMode="SortMode.Multiple"
             Hover="true" Striped="true">
  <Columns>
    <PropertyColumn Property="x => x.PartNumber" Title="Part #" />
    <PropertyColumn Property="x => x.Quantity"   Title="Qty" />
    <PropertyColumn Property="x => x.UoM"        Title="UoM" />
    <PropertyColumn Property="x => x.UnitCost"   Title="Cost" />
  </Columns>
</MudDataGrid>
```

```csharp
// ServerData delegate
private async Task<GridData<BomItemRow>> LoadBomItems(GridState<BomItemRow> state)
{
    var sort  = state.SortDefinitions.FirstOrDefault();
    var result = await BomService.GetItemsPagedAsync(
        page: state.Page, pageSize: state.PageSize,
        sortField: sort?.SortBy, ascending: sort?.Descending == false,
        search: _search);
    return new GridData<BomItemRow> { Items = result.Items, TotalItems = result.Total };
}
```

```razor
@* Skeleton loading rows while ServerData is in-flight *@
@if (_loading)
{
    @for (int i = 0; i < 10; i++)
    {
        <MudSkeleton Height="40px" Class="mb-1" />
    }
}
```

```razor
@* Revision compare chips — color + icon + label *@
<MudChip Color="Color.Success" Icon="@Icons.Material.Filled.Add">Added</MudChip>
<MudChip Color="Color.Error"   Icon="@Icons.Material.Filled.Remove">Removed</MudChip>
<MudChip Color="Color.Warning" Icon="@Icons.Material.Filled.Edit">Changed</MudChip>
<MudChip Color="Color.Info"    Icon="@Icons.Material.Filled.SwapVert">Moved</MudChip>
```

## Anti-Patterns

- ❌ `Items="@allBomItems"` on a ~7,775-row grid — always use `ServerData`.
- ❌ Filtering / sorting after `.ToListAsync()` — push predicates into the EF query.
- ❌ Putting business or diff logic in Razor markup — call a service instead.
- ❌ `MudThemeProvider` / `MudDialogProvider` added more than once — duplicate providers cause subtle bugs.
- ❌ Color-only diff indicators in revision compare — always pair with an icon and label.
- ❌ Nesting dialogs two or more levels deep — use `MudDrawer` for secondary content.
- ❌ `MudProgressCircular` as the sole loading indicator for layout-heavy data — use `MudSkeleton`.
- ❌ Opening a dialog to say "Record saved" — that's a snackbar.
- ❌ Building the full BOM tree from N client-side round-trips — assemble server-side.
- ❌ Mixing default Bootstrap template styles with Mud components — visual conflicts.
- ❌ Querying the server on every keypress without a debounce interval.
