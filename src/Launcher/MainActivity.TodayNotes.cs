using Android.Views;
using Android.Widget;
using Launcher.Core;
using LauncherApp.Services;
using LauncherApp.UI;

namespace LauncherApp;

public partial class MainActivity
{
    private string? todayNoteId;
    private WorkspaceNote? blankTodayNote;
    private const string NotesPanelTag = "today-notes-content";
    private const string NewTodayNoteTag = "today-new-note";

    private void CreateNote(string title)
    {
        if (state.Notes.Count >= 200)
        {
            Toast(Localize(Resource.String.ui_the_note_limit_is_200));
            return;
        }
        var note = new WorkspaceNote { Title = title.Length == 0 ? "" : LauncherState.CleanName(title, Localize(Resource.String.ui_note)) };
        if (note.Title.Length > 0)
            state.Notes.Add(note);
        OpenTodayNote(note, save: note.Title.Length > 0);
    }

    private void OpenTodayNote(WorkspaceNote note, bool save = false)
    {
        blankTodayNote = state.Notes.Any(n => n.Id == note.Id) ? null : note;
        todayNoteId = note.Id;
        bool reveal = !state.NotesVisible || state.RootHidden.Contains("notes") || state.CollapsedCards.GetValueOrDefault("notes");
        state.NotesVisible = true;
        state.RootHidden.Remove("notes");
        state.CollapsedCards["notes"] = false;
        if (save || reveal)
            Save();
        FlushNoteSaves();
        if (!reveal && page == "Root" && !searching && body.FindViewWithTag(NotesPanelTag) is LinearLayout panel)
            BuildTodayNotes(panel);
        else
            Navigate("Root");
        var viewport = scroll;
        viewport.Post(() =>
        {
            if (ReferenceEquals(scroll, viewport) && body.FindViewWithTag("root-card:notes") is { } card)
                viewport.SmoothScrollTo(0, card.Top);
        });
    }

    private void ShowTodayNoteList()
    {
        todayNoteId = null;
        blankTodayNote = null;
        HideKeyboard();
        WorkspaceEditing.NoteId = null;
        FlushNoteSaves();
        if (body.FindViewWithTag(NotesPanelTag) is LinearLayout panel)
            BuildTodayNotes(panel);
    }

    private void BuildTodayNotes(LinearLayout panel)
    {
        panel.Tag = NotesPanelTag;
        panel.FocusableInTouchMode = true;
        panel.RemoveAllViews();
        var note = state.Notes.FirstOrDefault(n => n.Id == todayNoteId) ?? blankTodayNote;
        if (body.FindViewWithTag(NewTodayNoteTag) is { } newNote)
            newNote.Visibility = note is null ? ViewStates.Visible : ViewStates.Gone;
        if (note is not null)
        {
            BuildTodayNoteEditor(panel, note);
            return;
        }
        todayNoteId = null;
        if (state.Notes.Count == 0)
        {
            Paragraph(Localize(Resource.String.today_no_notes), panel);
            return;
        }
        var notes = state.Notes.OrderByDescending(n => n.UpdatedAt).ToArray();
        var list = Stack();
        panel.AddView(list, Match());
        int shown = 0;
        void ShowBatch()
        {
            int end = Math.Min(shown + 6, notes.Length);
            while (shown < end)
            {
                var entry = notes[shown++];
                var row = Stack(true);
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetMinimumHeight(Dp(56));
                row.SetPadding(Dp(4), Dp(6), Dp(4), Dp(6));
                var labels = Stack();
                void Line(string value, bool title)
                {
                    var line = Text(value, title ? 15 : 13, title, title ? palette.Text : palette.Muted);
                    line.SetSingleLine(true);
                    line.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                    labels.AddView(line, Match());
                }
                Line(entry.Title, true);
                string preview = entry.Checklist ? Counted(Checklist.Read(entry.Text).Count(t => !t.Done), Resource.Plurals.today_tasks_left)
                    : entry.Text.TrimStart().Split('\n', 2)[0].TrimEnd();
                if (preview.Length > 0 && preview != entry.Title)
                    Line(preview, false);
                row.AddView(labels, new LinearLayout.LayoutParams(0, -2, 1));
                row.AddView(new GlyphView(this, "chevron", palette.Muted), new LinearLayout.LayoutParams(Dp(16), Dp(16)));
                TouchFeedback(row);
                row.Click += (_, _) => OpenTodayNote(entry);
                list.AddView(row, Match());
            }
        }
        ShowBatch();
        if (shown < notes.Length)
        {
            var more = Button(Localize(Resource.String.today_more_notes), ShowBatch);
            more.Click += (_, _) => { if (shown == notes.Length) more.Visibility = ViewStates.Gone; };
            panel.AddView(more, Match());
        }
    }

    private void BuildTodayNoteEditor(LinearLayout panel, WorkspaceNote note)
    {
        var tools = Stack(true);
        tools.SetGravity(GravityFlags.CenterVertical);
        var back = Stack(true);
        back.SetGravity(GravityFlags.CenterVertical);
        back.SetMinimumHeight(Dp(48));
        back.SetPaddingRelative(Dp(4), 0, Dp(12), 0);
        back.ContentDescription = Localize(Resource.String.today_all_notes);
        back.AddView(new GlyphView(this, "back", palette.Accent), new LinearLayout.LayoutParams(Dp(18), Dp(18)));
        var backLabel = Text(Localize(Resource.String.today_all_notes), 14, true, palette.Accent);
        backLabel.SetPaddingRelative(Dp(6), 0, 0, 0);
        back.AddView(backLabel);
        TouchFeedback(back, 12);
        back.Click += (_, _) => ShowTodayNoteList();
        tools.AddView(back);
        tools.AddView(new Space(this), new LinearLayout.LayoutParams(0, 1, 1));
        var delete = TodayIcon("trash", Resource.String.today_delete_note, () =>
            Confirm(Localize(Resource.String.today_delete_note), Localize(Resource.String.today_delete_named_note, note.Title),
                Localize(Resource.String.ui_delete), () =>
                {
                    state.Notes.RemoveAll(n => n.Id == note.Id);
                    state.DeletedNoteIds.Add(note.Id);
                    pendingNotes.Remove(note.Id);
                    Save();
                    ShowTodayNoteList();
                }));
        delete.Visibility = blankTodayNote is null ? ViewStates.Visible : ViewStates.Gone;
        tools.AddView(delete);
        panel.AddView(tools, Match());

        var title = new EditText(this) { Text = note.Title, Hint = Localize(Resource.String.ui_note_title), TextSize = 23, Background = null };
        title.SetSingleLine(true);
        title.SetMinimumHeight(Dp(48));
        title.SetPaddingRelative(Dp(4), Dp(6), Dp(4), Dp(4));
        title.SetFilters([new Android.Text.InputFilterLengthFilter(48)]);
        StyleEntry(title);
        title.Typeface = bold;
        panel.AddView(title, Match());
        void TrackFocus(EditText field) => field.FocusChange += (_, e) =>
        {
            if (e.HasFocus) WorkspaceEditing.NoteId = note.Id;
            else if (WorkspaceEditing.NoteId == note.Id) WorkspaceEditing.NoteId = null;
        };
        void Changed()
        {
            if (blankTodayNote == note)
            {
                if (string.IsNullOrWhiteSpace(title.Text) && string.IsNullOrWhiteSpace(note.Text))
                    return;
                if (state.Notes.Count >= 200)
                {
                    Toast(Localize(Resource.String.ui_the_note_limit_is_200));
                    return;
                }
                state.Notes.Add(note);
                blankTodayNote = null;
                delete.Visibility = ViewStates.Visible;
            }
            note.Title = LauncherState.CleanName(title.Text, Localize(Resource.String.ui_note));
            note.UpdatedAt = Math.Max(Now, note.UpdatedAt + 1);
            QueueNoteSave(note);
        }
        TrackFocus(title);
        title.TextChanged += (_, _) => Changed();
        if (note.Checklist)
        {
            BuildChecklist(panel, note);
            return;
        }
        var input = new EditText(this)
        {
            Id = View.GenerateViewId(), Text = note.Text, Hint = Localize(Resource.String.ui_write_a_note),
            InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagMultiLine | Android.Text.InputTypes.TextFlagCapSentences,
            TextSize = 17, Typeface = regular, Gravity = GravityFlags.Top | GravityFlags.Start, Background = null
        };
        title.ImeOptions = Android.Views.InputMethods.ImeAction.Next;
        title.NextFocusForwardId = input.Id;
        input.SetPaddingRelative(Dp(4), Dp(4), Dp(4), Dp(12));
        input.SetLineSpacing(Dp(3), 1);
        input.SetMinLines(5);
        input.SetMaxLines(10);
        input.SetFilters([new Android.Text.InputFilterLengthFilter(WorkspaceNote.MaximumTextLength)]);
        StyleEntry(input);
        TrackFocus(input);
        input.TextChanged += (_, _) => { note.Text = input.Text ?? ""; Changed(); };
        panel.AddView(input, Match());
        var saveHint = Text(Localize(Resource.String.today_note_autosave), 12, color: palette.Muted);
        saveHint.SetPaddingRelative(Dp(4), Dp(8), Dp(4), Dp(4));
        panel.AddView(saveHint, Match());
    }
}
