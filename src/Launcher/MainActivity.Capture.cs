using Android.App;
using Android.Content;
using Android.Widget;
using Launcher.Core;
namespace LauncherApp;

public partial class MainActivity
{
    private void CreateNoteFromShare(string text)
    {
        if (state.Notes.Count >= 200)
        {
            Toast(Localize(Resource.String.ui_the_note_limit_is_200_export_or_remove_a));
            return;
        }
        string value = text.Trim();
        if (value.Length == 0)
            return;
        var note = new WorkspaceNote { Title = LauncherState.CleanName(value.Split('\n')[0], Localize(Resource.String.interface_captured_note)), Text = value[..Math.Min(value.Length, 20000)] };
        state.Notes.Add(note);
        state.RootOrder.Add("note:" + note.Id);
        state.CollapsedCards["note:" + note.Id] = false;
        Save();
        Navigate("Root");
    }
    private void HandleSharedContent(Intent? intent)
    {
        if (intent?.Action != Intent.ActionSend)
            return;
        string text = intent.GetStringExtra(Intent.ExtraText) ?? "", subject = intent.GetStringExtra(Intent.ExtraSubject) ?? "";
        intent.RemoveExtra(Intent.ExtraText);
        intent.RemoveExtra(Intent.ExtraSubject);
        intent.SetAction(Intent.ActionMain);
        if (text.Length == 0)
        {
            Toast(Localize(Resource.String.ui_share_text_or_a_link_to_capture_it_in));
            return;
        }
        text = text[..Math.Min(20000, text.Length)];
        string captured = text;
        handler.Post(() =>
        {
            EditText? title = null, content = null;
            Sheet(Localize(Resource.String.ui_capture_in_launcher), (panel, dialog) =>
            {
                title = FormField(panel, Localize(Resource.String.ui_title), LauncherState.CleanName(subject.Length > 0 ? subject : captured.Split('\n')[0], Localize(Resource.String.interface_captured_note)));
                content = FormField(panel, Localize(Resource.String.ui_content), captured, multiline: true);
                content.SetFilters([new Android.Text.InputFilterLengthFilter(20000)]);
                Paragraph(Localize(Resource.String.ui_saved_locally_as_a_note_nothing_is_uploaded), panel);
            }, (footer, dialog) => DialogActions(footer, (Localize(Resource.String.ui_cancel), dialog.Dismiss), (Localize(Resource.String.ui_save_note), () =>
            {
                if (state.Notes.Count >= 200)
                {
                    Toast(Localize(Resource.String.ui_the_note_limit_is_200));
                    return;
                }
                var note = new WorkspaceNote { Title = LauncherState.CleanName(title?.Text, Localize(Resource.String.interface_captured_note)), Text = content?.Text ?? "" };
                state.Notes.Add(note);
                state.RootOrder.Add("note:" + note.Id);
                Save();
                dialog.Dismiss();
                Navigate("Root");
            }
            )));
        });
    }
}
