# Specialist Plan 07: Download Queue Persistence & Restore

## Objective
Persist the download queue across sessions:
1. **On close** — if the queue contains anything not fully completed, ask the
   user whether to save it.
2. **On crash** — the latest queue state must always be on disk, without any
   user interaction (and ideally survive even a hard kill).
3. **On startup** — if a saved queue exists, restore it into the queue grid.

---

## 1. Current State (context)

- `MainViewModel.QueueTracks` is an `ObservableCollection<TrackItemViewModel>`
  held only in memory; nothing is persisted today.
- `MainWindow.xaml.cs` already hooks `Closing` (saves settings via
  `SaveCurrentSettingsCommand`) and already implements a view-side confirmation
  dialog pattern (`RequestClearQueueConfirmation` event → `MessageBox`).
- Settings persistence precedent: `JsonSettingsService` writes
  `%LOCALAPPDATA%\YtDlpAudio\settings.json` atomically (`.tmp` + `File.Move`).
  The same pattern should be reused for the queue file.
- Active download states are centralized in
  `MainViewModel.IsActiveDownloadState` (`Analyzing`, `Downloading`,
  `ExtractingAudio`, `Tagging`, `EmbeddingThumbnail`); terminal states are
  `Completed`, `Failed`, `Cancelled`, plus initial `Queued`.

---

## 2. Design

### 2.1 Data model & storage (Core + Infrastructure)

New Core model `SavedQueueSnapshot`:

```csharp
public record SavedQueueSnapshot(
    DateTimeOffset SavedAt,
    IReadOnlyList<SavedQueueItem> Items);

public record SavedQueueItem(
    string Id,
    string Title,
    string Artist,
    string Url,
    bool IsPlaylist,
    bool IsSelected,
    string OutputFolderName,
    TimeSpan? Duration,
    string? ThumbnailUrl,
    DownloadState State,   // terminal states only after normalization
    string? ErrorMessage);
```

New Core interface + Infrastructure implementation:

```csharp
public interface ISavedQueueService
{
    Task<SavedQueueSnapshot?> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(SavedQueueSnapshot snapshot, CancellationToken ct = default);
    Task ClearAsync(CancellationToken ct = default);
}
```

- `JsonSavedQueueService` writes
  `%LOCALAPPDATA%\YtDlpAudio\saved-queue.json` (portable: next to exe),
  atomic `.tmp` + `File.Move` like `JsonSettingsService`.
- Corrupt/unreadable file → `LoadAsync` returns `null` (never block startup).
- Add `SavedQueueFilePath` to `IAppPathsService`/`AppPathsService`.
- Deliberately **not** part of `UserSettings` — the queue is transient session
  state, settings are user preferences; separate file keeps both small and
  avoids rewriting settings on every progress tick.

### 2.2 State normalization on save

Snapshot stores only restorable data. Mapping when serializing:

| Live state                | Persisted state |
|---------------------------|-----------------|
| `Queued`                  | `Queued`        |
| Active (`Downloading`, `Analyzing`, `ExtractingAudio`, `Tagging`, `EmbeddingThumbnail`) | `Queued` (work is lost anyway; row returns to queue for retry) |
| `Completed`               | `Completed`     |
| `Failed` / `Cancelled`    | `Failed` / `Cancelled` (kept so the user sees what happened) |

Runtime-only fields (`Progress`, `Speed`, `Eta`) are not persisted; restored
rows start at 0 / empty.

### 2.3 Crash safety — periodic debounced autosave

Requirement "on a crash the latest queue status should **always** be saved"
rules out relying solely on `Closing` (crash, kill, power loss never run it).

- `MainViewModel` gains a debounced autosave: any mutation of the queue
  (add/remove/state change/selection change) schedules a save after ~2 s of
  quiet (single reused `CancellationTokenSource`, reset on each change).
- Queue sizes are small (JSON, tens of KB) so the write cost is negligible.
- Additionally, best-effort synchronous save in global handlers as a belt-and-
  braces measure for graceful-but-unexpected exits:
  - `DispatcherUnhandledException` (mark handled only if save succeeded),
  - `AppDomain.CurrentDomain.UnhandledException`,
  - `TaskScheduler.UnobservedTaskException`.
- The debounced autosave alone already covers hard kills; the handlers cover
  fast successive crashes where the debounce hasn't fired yet.

### 2.4 Close flow — ask to save when queue not all completed

- New VM method `PrepareForCloseAsync()`:
  1. Queue empty **or** every row `Completed` → flush autosave as
     `ClearAsync` (nothing to restore next time), allow close.
  2. Otherwise raise a new view event `RequestQueueSaveOnCloseConfirmation`
     (same pattern as `RequestClearQueueConfirmation`):
     *"The download queue has N unfinished item(s). Save it to restore on
     next start?"* — **Yes / No / Cancel**.
     - **Yes** → `SaveAsync` snapshot, allow close.
     - **No** → `ClearAsync`, allow close.
     - **Cancel** → abort close (return `false`), window stays open.
  3. If `IsDownloadingQueue` is true, the message changes: downloads will be
     cancelled by closing; ask the same question (cancel and prompt, do
     **not** block the close — the autosave already captured everything,
     worst case rows come back as `Queued`).
- `MainWindow.Closing` becomes async with a re-entrancy guard:
  ```csharp
  private bool _closeAllowed;
  async void OnClosingAsync(object? s, CancelEventArgs e)
  {
      if (_closeAllowed) return;
      e.Cancel = true;
      bool proceed = await _viewModel.PrepareForCloseAsync();
      if (proceed) { _closeAllowed = true; Close(); }
  }
  ```
  Settings save stays as-is inside `PrepareForCloseAsync`.

### 2.5 Restore on startup

- In `InitializeAsync` (after dependency check), call
  `ISavedQueueService.LoadAsync`; if a snapshot exists and is non-empty:
  - Recreate `TrackItemViewModel` rows in saved order, mapping persisted
    states directly (active states were already normalized to `Queued` at save
    time).
  - Optional freshness guard: ignore snapshots older than a configurable age
    (recommendation: none for v1, but log `SavedAt`).
  - Status message: *"Restored N item(s) from your previous session."*
  - The file is **kept** (not consumed) so another crash before any user
    action still recovers; it is overwritten/cleared by the next close flow.

---

## 3. Files to Change

| File | Change |
|------|--------|
| `src/YtDlpAudio.Core/Models/SavedQueueSnapshot.cs` | **New** — snapshot + item records |
| `src/YtDlpAudio.Core/Services/ISavedQueueService.cs` | **New** — interface |
| `src/YtDlpAudio.Infrastructure/Services/JsonSavedQueueService.cs` | **New** — atomic JSON impl |
| `src/YtDlpAudio.Core/Services/IAppPathsService.cs` + `AppPathsService.cs` | Add `SavedQueueFilePath` |
| `src/YtDlpAudio.UI/ViewModels/MainViewModel.cs` | Autosave debounce, `PrepareForCloseAsync`, confirmation event, restore in `InitializeAsync` |
| `src/YtDlpAudio.UI/Views/MainWindow.xaml.cs` | Async `Closing` with `_closeAllowed` guard; new confirmation dialog |
| `src/YtDlpAudio.UI/App.xaml.cs` | Register `ISavedQueueService`; global exception handlers with best-effort save |
| `tests/YtDlpAudio.Core.Tests/SavedQueueServiceTests.cs` | **New** |
| `tests/YtDlpAudio.Core.Tests/MainViewModelQueueTests.cs` | Restore + close-flow tests |

---

## 4. Test Plan

- `JsonSavedQueueService`: round-trip save/load; corrupt file → `null`;
  `ClearAsync` removes file; atomic write leaves no `.tmp` behind.
- Normalization: active states serialize as `Queued`; terminal states survive.
- `MainViewModel`:
  - `InitializeAsync` restores rows (order, fields, `IsSelected`) when a
    snapshot exists; no-op when absent/corrupt.
  - Close with all-completed queue → `ClearAsync`, no prompt.
  - Close with unfinished queue + "Yes" → save called; + "No" → clear
    called; + "Cancel" → close aborted, no save/clear.
  - Autosave fires after debounce following queue mutation.
- Existing 79 tests must keep passing (constructor additions are optional
  parameters or injected fakes).

---

## 5. Resolved Decisions

1. **Closing during an active download** — cancel downloads and prompt to
   save (non-blocking).
2. **Should completed rows be restored too?** — yes, keep them (user can
   clear completed rows explicitly; hiding them may confuse).
3. **Prompt shape** — Yes / No / Cancel (Cancel aborts close).
4. **Autosave debounce interval** — 2 s.