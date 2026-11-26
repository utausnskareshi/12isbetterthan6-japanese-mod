using Ibt6JpPatch.Core.Text;

namespace Ibt6JpPatch.App;

/// <summary>
/// Every message box of this tool. The user's profile folder is masked (users are asked to send screenshots when they
/// report a problem), and the lines are broken at natural places: Windows breaks a message box line wherever it is
/// full, even inside a word (see <see cref="MessageWrapper"/>).
/// </summary>
internal static class Dialogs
{
    public static DialogResult Show(IWin32Window? owner, string text, MessageBoxButtons buttons, MessageBoxIcon icon)
    {
        string body = MessageWrapper.Wrap(AppInfo.Mask(text), MessageWrapper.MessageBoxWidth);
        return owner is null
            ? MessageBox.Show(body, AppInfo.Title, buttons, icon)
            : MessageBox.Show(owner, body, AppInfo.Title, buttons, icon);
    }
}
