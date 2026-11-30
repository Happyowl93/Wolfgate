using System.Linq;
using Content.Client._WG.CustomMarkings.UI;
using Content.Client._WG.Stylesheets;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.CustomMarkings;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Timer = Robust.Shared.Timing.Timer;

namespace Content.Client._WG.CharacterStudio.UI;

// The top bar: the player's saved bodies and markings in one list, and saving. The server takes one body every two
// seconds and one marking every second, so what is saved together goes to it one by one.
public sealed partial class CharacterStudioWindow
{
    /// <summary>The server's pause between saves of one kind, and a little for the way there.</summary>
    private static readonly TimeSpan BodyPause = TimeSpan.FromSeconds(2.1);

    private static readonly TimeSpan MarkingPause = TimeSpan.FromSeconds(1.1);

    /// <summary>How often a save the server found too soon is sent again.</summary>
    private const int MaxRetries = 3;

    /// <summary>A saved body or a saved marking, as the list has them.</summary>
    private readonly record struct LibraryItem(BodyRigEntry? Body, CustomMarkingEntry? Marking)
    {
        public int? Slot => Body != null ? Body.Slot : Marking?.Slot;

        public int Id => Body?.Id ?? Marking?.Id ?? 0;
    }

    private readonly List<LibraryItem> _items = new();

    private OptionButton _library = default!;
    private Button _browseButton = default!;
    private Button _loadButton = default!;
    private Button _sharedButton = default!;
    private Button _deleteButton = default!;
    private Button _saveButton = default!;
    private Button _saveNewButton = default!;
    private Button _wearButton = default!;
    private CustomMarkingIconButton _undoButton = default!;
    private CustomMarkingIconButton _redoButton = default!;

    /// <summary>The item whose Delete was pressed once and waits for a second press.</summary>
    private LibraryItem? _confirmingDelete;

    /// <summary>What is left to save: markings by key, or the body as null.</summary>
    private readonly Queue<int?> _queue = new();

    private bool _saving;
    private bool _wearAfter;
    private bool _closeAfter;
    private int _retries;
    private int _bodyRequest = -1;
    private int _markingRequest = -1;
    private TimeSpan _nextBodySave;
    private TimeSpan _nextMarkingSave;

    /// <summary>The body as it was when Save was pressed, which is what is sent and what the answer is about.</summary>
    private (int Key, BodyRigData Body, int Entry, string? Hash, string Name, bool Changed)? _sentBody;

    private StudioMarking? _sentMarking;

    /// <summary>The marking that is saved as a new one, beside the one it was opened from.</summary>
    private int? _freshMarking;

    /// <summary>What the character wears that has been saved as something else, from what it was.</summary>
    private readonly Dictionary<CustomMarking, CustomMarking> _swapped = new();

    /// <summary>The body the character wore that has been saved as something else.</summary>
    private (string Old, string New)? _swappedBody;

    private Control BuildTopBar()
    {
        _library = new OptionButton { MinWidth = 240 };
        _library.OnItemSelected += args =>
        {
            _library.SelectId(args.Id);
            _confirmingDelete = null;
            FillTopBar();
        };
        _browseButton = TextButton("wg-character-studio-browse", OpenBrowser);
        _loadButton = TextButton("wg-character-studio-load", LoadSelected);
        _sharedButton = new Button
        {
            Text = Loc.GetString("wg-custom-marking-library-all-characters"),
            ToggleMode = true,
            StyleClasses = { StyleWolfgate.StyleClassCreatorToggle },
        };
        _sharedButton.OnToggled += args => SetScope(args.Pressed);
        _deleteButton = TextButton("wg-character-studio-delete", DeleteSelected);
        _undoButton = Command("undo", "wg-custom-marking-editor-undo", Undo);
        _redoButton = Command("redo", "wg-custom-marking-editor-redo", Redo);
        _saveButton = TextButton("wg-character-studio-save", () => Save(false, false));
        _saveNewButton = TextButton("wg-character-studio-save-new", SaveAsNew);
        _wearButton = TextButton("wg-character-studio-wear", () => Save(true, false));
        _wearButton.AddStyleClass(StyleWolfgate.StyleClassCreatorPrimary);
        return Row(
            FieldLabel("wg-character-studio-library"), _library, _loadButton, _sharedButton, _deleteButton, _browseButton,
            new Control { HorizontalExpand = true },
            _undoButton, _redoButton, new Control { MinWidth = 8 }, _saveButton, _saveNewButton, _wearButton);
    }

    private LibraryItem? SelectedItem =>
        _library.ItemCount > 0 && _library.SelectedId >= 0 && _library.SelectedId < _items.Count ? _items[_library.SelectedId] : null;

    /// <summary>Lists the saved bodies and markings offered to the character.</summary>
    private void FillLibrary()
    {
        var selected = SelectedItem;
        _items.Clear();
        _library.Clear();
        if (BodiesEnabled)
        {
            foreach (var body in _bodies.Library ?? Array.Empty<BodyRigEntry>())
            {
                if (!body.Part && body.OfferedTo(_slot))
                    _items.Add(new LibraryItem(body, null));
            }
        }

        foreach (var marking in _markings.Library ?? Array.Empty<CustomMarkingEntry>())
        {
            if (marking.OfferedTo(_slot))
                _items.Add(new LibraryItem(null, marking));
        }

        for (var i = 0; i < _items.Count; i++)
        {
            var name = _items[i].Body is { } body
                ? Loc.GetString("wg-character-studio-library-body", ("name", body.Name))
                : Loc.GetString("wg-character-studio-library-marking", ("name", _items[i].Marking!.Value.Name));
            _library.AddItem(name, i);
        }

        if (selected is not { } before)
            return;

        var at = _items.FindIndex(item => item.Id == before.Id && item.Body == null == (before.Body == null));
        if (at >= 0)
            _library.SelectId(at);
    }

    private void FillTopBar()
    {
        var item = SelectedItem;
        var none = item == null ? Loc.GetString("wg-character-studio-reason-library") : null;
        _library.Disabled = item == null;
        Allow(_loadButton, Loc.GetString("wg-character-studio-load-tooltip"), none);
        _sharedButton.Pressed = item is { Slot: null };
        Allow(_sharedButton, Loc.GetString("wg-character-studio-shared-tooltip"),
            none ?? (item!.Value.Slot == null && _slot == null ? Loc.GetString("wg-custom-marking-reason-unsaved-character") : null));
        var confirming = item != null && _confirmingDelete == item;
        _deleteButton.Text = Loc.GetString(confirming ? "wg-custom-marking-library-delete-confirm" : "wg-character-studio-delete");
        var busy = _saving ? Loc.GetString("wg-character-studio-saving") : null;
        Allow(_deleteButton, Loc.GetString("wg-character-studio-delete-tooltip"), none ?? busy);

        Allow(_browseButton, Loc.GetString("wg-character-studio-browse-tooltip"),
            BodiesEnabled ? null : Loc.GetString("wg-body-rig-error-disabled"));
        _undoButton.Disabled = !_doc.CanUndo;
        _redoButton.Disabled = !_doc.CanRedo;
        Allow(_saveButton, Loc.GetString("wg-character-studio-save-tooltip"), busy);
        Allow(_saveNewButton, Loc.GetString("wg-character-studio-save-new-tooltip"),
            busy ?? (PickedMarking == null && _doc.Body == null ? Loc.GetString("wg-character-studio-reason-save-new") : null));
        Allow(_wearButton, Loc.GetString("wg-character-studio-wear-tooltip"),
            busy ?? (_released ? Loc.GetString("wg-character-studio-reason-released") : null));
    }

    private void OnLibraryUpdated()
    {
        MatchEntries();
        Changed(false);
    }

    /// <summary>Finds the library entries of what is open, and lets go of those that were deleted.</summary>
    private void MatchEntries()
    {
        if (_markings.Library is { } markings)
        {
            foreach (var marking in _doc.Markings.ToList())
            {
                if (marking.Entry is { } old && markings.All(e => e.Id != old.Id))
                    _doc.UpdateMarking(marking.Key, m => m with { Entry = null });

                if (marking.Entry != null || marking.Hash == null)
                    continue;

                foreach (var entry in markings)
                {
                    if (entry.Hash != marking.Hash || entry.Placement != marking.Placement || !entry.OfferedTo(_slot))
                        continue;

                    // One that was named here keeps that name.
                    _doc.UpdateMarking(marking.Key, m => m with { Entry = entry, Name = m.Name.Length > 0 ? m.Name : entry.Name });
                    break;
                }
            }
        }

        if (_bodies.Library is { } bodies && _doc.Body is { } body)
        {
            if (_doc.BodyEntry != 0 && bodies.All(e => e.Id != _doc.BodyEntry))
                _doc.BodyEntryGone();

            // The body the character wears may be one of these; it gets its saved name, unless it was renamed here.
            if (_doc.BodyEntry == 0 && _doc.BodyHash is { } hash && bodies.FirstOrDefault(e => !e.Part && e.Hash == hash && e.OfferedTo(_slot)) is { } worn)
            {
                var renamed = _doc.BodyName != _doc.SourceName;
                _doc.BodySaved(_doc.BodyKey, body, worn.Id, worn.Hash, worn.Name);
                if (!renamed)
                    _doc.BodyName = worn.Name;
            }
        }

        FillLibrary();
    }

    private void LoadSelected()
    {
        if (SelectedItem is not { } item)
            return;

        EndStroke();
        if (item.Body is { } body)
        {
            LoadBody(body.Hash, body.Id, body.Name, true);
        }
        else if (item.Marking is { } marking)
        {
            if (ReadArt(marking.Hash) is { } art)
                OpenMarking(marking, art, marking.Name, step: true);
            else
                SetStatus(Loc.GetString("wg-custom-marking-reason-loading"), false);
        }
    }

    /// <summary>Opens a saved body, asking the server for it first if this client hasn't seen it.</summary>
    /// <param name="step">Whether it can be undone.</param>
    private void LoadBody(string hash, int entry, string name, bool step)
    {
        if (!_bodies.TryGetBody(hash, out var body))
        {
            StopLoading();
            _loading = (hash, entry, name, step);
            if (_bodies.IsMissing(hash))
            {
                OnBodyMissing(hash);
                return;
            }

            SetStatus(Loc.GetString("wg-character-studio-loading"), false);
            return;
        }

        StopLoading();
        if (!step)
            _unread = null;

        SetStatus(string.Empty, false);
        _hidden.Clear();
        if (name.Length == 0)
            name = Loc.GetString("wg-character-studio-body-default");

        _doc.OpenBody(body.Clone(), entry, hash, name, step);
        MatchEntries();
        if (!step)
            return;

        _pick = StudioPick.Body;
        AfterEdit();
    }

    /// <summary>
    /// No longer waits for a body: something else was opened in its place. The one the character wears stays on it
    /// until another is put on.
    /// </summary>
    private void StopLoading()
    {
        if (_loading is { Step: false } worn)
            _unread = worn.Hash;

        _loading = null;
    }

    /// <summary>The server has no such body to show, or an admin blocked it.</summary>
    private void OnBodyMissing(string hash)
    {
        if (_loading is not { } loading || loading.Hash != hash)
            return;

        StopLoading();
        SetStatus(Loc.GetString("wg-body-rig-error-missing"), true);
        FillTopBar();
    }

    private void OnBodyLoaded(string hash)
    {
        if (_loading is not { } loading || loading.Hash != hash)
            return;

        // What was drawn while waiting is not thrown away for the body the character wears already.
        if (!loading.Step && _doc.Body != null)
        {
            _loading = null;
            return;
        }

        LoadBody(loading.Hash, loading.Entry, loading.Name, loading.Step);
        if (!loading.Step)
            AfterEdit();
    }

    private void OnArtLoaded(string hash)
    {
        foreach (var marking in _doc.Markings.ToList())
        {
            if (marking.Hash != hash)
                continue;

            if (marking.Art == null && ReadArt(hash) is { } art)
            {
                _doc.UpdateMarking(marking.Key, m => m with { Art = art });
                if (_pick == StudioPick.Marking(marking.Key))
                    LoadSketch();
            }

            Changed();
        }
    }

    private void SetScope(bool shared)
    {
        if (_filling || SelectedItem is not { } item)
            return;

        if (item.Body is { } body)
            _bodies.SetScope(body.Id, shared ? null : _slot);
        else if (item.Marking is { } marking)
            _markings.SetScope(marking.Id, shared ? null : _slot);
    }

    /// <summary>Deletes the saved body or marking picked. It takes two presses; what is open of it stays open.</summary>
    private void DeleteSelected()
    {
        if (SelectedItem is not { } item)
            return;

        if (_confirmingDelete != item)
        {
            _confirmingDelete = item;
            FillTopBar();
            return;
        }

        _confirmingDelete = null;
        if (item.Body is { } body)
            _bodies.Delete(body.Id);
        else if (item.Marking is { } marking)
            _markings.Delete(marking.Id);
    }

    #region Saving

    /// <summary>Saves everything that changed, and puts it on the character.</summary>
    /// <param name="wear">Whether the character then wears all that is open here, instead of only what it wore already.</param>
    /// <param name="close">Whether the window closes when all of it is saved.</param>
    public void Save(bool wear, bool close)
    {
        if (_saving)
            return;

        if (_keeping)
        {
            SetStatus(Loc.GetString("wg-character-studio-saving"), false);
            return;
        }

        EndStroke();
        if (_doc.Body is { } body && BodyRigRules.Validate(StudioDocument.Copy(body), _bodies.Limits) is { } error)
        {
            ShowFault(error);
            return;
        }

        wear &= !_released;
        if (wear && _doc.Markings.Count(m => !IsEmpty(m)) > MaxWorn)
        {
            SetStatus(Loc.GetString("wg-character-studio-error-worn", ("max", MaxWorn)), true);
            return;
        }

        // Unchanged art is kept by the server, but what it doesn't have can't be sent before it is here.
        if (_doc.Markings.FirstOrDefault(m => m.Unsaved && !IsEmpty(m) && m.Art == null && SendsArt(m)) is { } missing)
        {
            SetStatus(Loc.GetString("wg-character-studio-error-art", ("name", MarkingName(missing))), true);
            return;
        }

        _queue.Clear();
        _sentBody = null;
        _freshMarking = null;
        if (_doc.BodyUnsaved)
        {
            // A body that is only renamed isn't sent again.
            _sentBody = (_doc.BodyKey, _doc.Body!, _doc.BodyEntry, _doc.SourceHash, _doc.BodyName, _doc.BodyChanged || _doc.BodyEntry == 0);
            _queue.Enqueue(null);
        }

        foreach (var marking in _doc.Markings)
        {
            if (marking.Unsaved && !IsEmpty(marking))
                _queue.Enqueue(marking.Key);
        }

        StartSaving(wear, close);
    }

    /// <summary>
    /// Saves the layer worked on as a new item and goes on with that one; what it was opened from stays in the library
    /// as it is.
    /// </summary>
    public void SaveAsNew()
    {
        if (_saving || _keeping)
        {
            SetStatus(Loc.GetString("wg-character-studio-saving"), false);
            return;
        }

        EndStroke();
        if (PickedMarking is { } marking)
        {
            if (marking.Art == null)
            {
                SetStatus(Loc.GetString("wg-character-studio-error-art", ("name", MarkingName(marking))), true);
                return;
            }

            _queue.Clear();
            _sentBody = null;
            _freshMarking = marking.Key;
            if (marking.Entry is { } entry && entry.Name == marking.Name)
            {
                var name = CustomMarkingRules.CleanName(Loc.GetString("wg-character-studio-part-copied", ("name", MarkingName(marking))));
                _doc.UpdateMarking(marking.Key, m => m with { Name = name });
            }

            _queue.Enqueue(marking.Key);
        }
        else if (_doc.Body is { } body)
        {
            if (BodyRigRules.Validate(StudioDocument.Copy(body), _bodies.Limits) is { } error)
            {
                ShowFault(error);
                return;
            }

            _queue.Clear();
            _freshMarking = null;
            if (_doc.BodyEntry != 0 && _doc.BodyName == _doc.SourceName)
                _doc.BodyName = BodyRigRules.CleanName(Loc.GetString("wg-character-studio-part-copied", ("name", _doc.BodyName)));

            _sentBody = (_doc.BodyKey, body, 0, _doc.SourceHash, _doc.BodyName, true);
            _queue.Enqueue(null);
        }
        else
        {
            return;
        }

        StartSaving(false, false);
    }

    /// <summary>Says why a body can't be saved, and goes to the part that has to change.</summary>
    private void ShowFault(string error)
    {
        UpdateErrors();
        if (_fault is { } task)
        {
            var text = TaskText(task);
            GoTo(task);
            SetStatus(text, true);
            return;
        }

        SetStatus(_bodies.ErrorText(error), true);
    }

    private void StartSaving(bool wear, bool close)
    {
        _wearAfter = wear;
        _closeAfter = close;
        _retries = 0;
        _swapped.Clear();
        _swappedBody = null;
        _saving = true;
        SetStatus(Loc.GetString("wg-character-studio-saving"), false);
        FillTopBar();
        SaveNext();
    }

    private void SaveNext()
    {
        if (_queue.Count == 0)
        {
            FinishSaving();
            return;
        }

        var next = _queue.Peek();
        var wait = (next == null ? _nextBodySave : _nextMarkingSave) - _timing.RealTime;
        if (wait > TimeSpan.Zero)
        {
            Timer.Spawn(wait, SaveNext, _closed.Token);
            return;
        }

        _queue.Dequeue();
        if (next is { } key)
            SendMarking(key);
        else
            SendBody();
    }

    private void SendBody()
    {
        if (_sentBody is not { } sent)
        {
            SaveNext();
            return;
        }

        var name = BodyRigRules.CleanName(sent.Name);
        if (name.Length == 0)
            name = Loc.GetString("wg-character-studio-body-default");

        _bodyRequest = _bodies.Save(sent.Entry, name, sent.Changed ? sent.Body : null, _slot);
        _nextBodySave = _timing.RealTime + BodyPause;
    }

    /// <summary>Whether saving a marking takes its art: its entry has other art, or it has none.</summary>
    private static bool SendsArt(StudioMarking marking)
    {
        return marking.Entry == null || marking.Hash != marking.Entry.Value.Hash;
    }

    private void SendMarking(int key)
    {
        if (_doc.Marking(key) is not { } marking || marking.Art == null && SendsArt(marking))
        {
            SaveNext();
            return;
        }

        // Unchanged art isn't sent again: the server keeps what the entry has.
        _sentMarking = marking;
        var fresh = _freshMarking == key;
        _markingRequest = _markings.Save(fresh ? 0 : marking.Entry?.Id ?? 0, CustomMarkingRules.CleanName(marking.Name), marking.Placement,
            fresh || SendsArt(marking) ? marking.Art : null, marking.Slot);
        _nextMarkingSave = _timing.RealTime + MarkingPause;
    }

    private void OnBodySaved(BodyRigSaveResultEvent ev)
    {
        if (OnCopySaved(ev) || ev.Request != _bodyRequest || _sentBody is not { } sent)
            return;

        _bodyRequest = -1;
        if (ev.Entry is not { } saved)
        {
            if (!Retry(null, ev.Error == "wg-body-rig-error-cooldown"))
                FailSaving(ev.Error ?? "wg-body-rig-error-failed");

            return;
        }

        if (sent.Hash is { } before && before != saved.Hash)
            _swappedBody = (before, saved.Hash);

        // Another body may have been opened, or this one drawn on or renamed, since it was sent.
        if (_doc.BodySaved(sent.Key, sent.Body, saved.Id, saved.Hash, saved.Name) && _doc.BodyName == sent.Name)
            _doc.BodyName = saved.Name;

        SaveNext();
    }

    private void OnMarkingSaved(CustomMarkingSaveResultEvent ev)
    {
        if (ev.Request != _markingRequest || _sentMarking is not { } sent)
            return;

        _markingRequest = -1;
        if (ev.Entry is not { } saved)
        {
            if (!Retry(sent.Key, ev.Error == "wg-custom-marking-error-cooldown"))
                FailSaving(ev.Error ?? "wg-custom-marking-error-failed");

            return;
        }

        if (sent.Art != null)
            _markings.Remember(saved.Hash, sent.Art);

        var worn = new CustomMarking(saved.Hash, saved.Placement);
        if (sent.Worn is { } old && old != worn)
            _swapped[old] = worn;

        // What was drawn on it since it was sent is still unsaved.
        _doc.UpdateMarking(sent.Key, marking => marking with
        {
            Entry = saved,
            Name = marking.Name == sent.Name ? saved.Name : marking.Name,
            Hash = ReferenceEquals(marking.Art, sent.Art) ? saved.Hash : marking.Hash,
            Worn = marking.Worn == null ? null : worn,
        });
        SaveNext();
    }

    /// <summary>Puts a save the server found too soon back at the front, a few times over.</summary>
    private bool Retry(int? item, bool tooSoon)
    {
        if (!tooSoon || ++_retries > MaxRetries)
            return false;

        var rest = _queue.ToList();
        _queue.Clear();
        _queue.Enqueue(item);
        foreach (var queued in rest)
        {
            _queue.Enqueue(queued);
        }

        SaveNext();
        return true;
    }

    private void FailSaving(string error)
    {
        _queue.Clear();
        _saving = false;
        // What was saved before it is, and the character goes on wearing what that became.
        PutOn(false);
        SetStatus(_bodies.ErrorText(error), true);
        Changed(false);
    }

    private void FinishSaving()
    {
        _saving = false;
        var status = !PutOn(_wearAfter) || !_wearAfter ? "wg-character-studio-saved"
            : _loading != null ? "wg-character-studio-worn-loading"
            : "wg-character-studio-worn";
        SetStatus(Loc.GetString(status), false);
        Changed();
        KeepDraft();
        if (_closeAfter)
            Close();
    }

    /// <summary>
    /// Has the character wear everything open here, or only swaps what it wears for what that was saved as.
    /// Markings put on elsewhere while the studio was open stay on. False when the creator is on another character.
    /// </summary>
    private bool PutOn(bool everything)
    {
        if (_released || _profile() is not { } character)
            return false;

        var worn = new List<CustomMarking>();
        if (everything)
        {
            foreach (var marking in _doc.Markings.ToList())
            {
                // One drawn on again while it was being saved is worn as it was saved.
                if (IsEmpty(marking) || (marking.Hash ?? marking.Entry?.Hash) is not { } hash)
                    continue;

                var put = new CustomMarking(hash, marking.Placement);
                if (!worn.Contains(put))
                    worn.Add(put);

                _doc.UpdateMarking(marking.Key, m => m with { Worn = put });
            }
        }

        foreach (var marking in character.CustomMarkings)
        {
            var now = _swapped.TryGetValue(marking, out var swapped) ? swapped : marking;
            if (worn.Contains(now) || worn.Count >= MaxWorn || everything && _opened.Contains(marking))
                continue;

            worn.Add(now);
        }

        foreach (var marking in worn)
        {
            _opened.Add(marking);
        }

        _swapped.Clear();
        if (!worn.SequenceEqual(character.CustomMarkings))
            OnWornChanged?.Invoke(worn);

        if (BodiesEnabled && _loading == null)
        {
            // A new body opened while the one before was being saved isn't there to be worn.
            var body = everything ? _doc.Body == null ? character.BodyRig == _unread ? _unread : null : _doc.SourceHash ?? character.BodyRig
                : _swappedBody is { } change && change.Old == character.BodyRig ? change.New
                : character.BodyRig;
            if (body != character.BodyRig)
                OnBodyChanged?.Invoke(body);
        }

        _swappedBody = null;
        ReadCharacter();
        return true;
    }

    #endregion
}
