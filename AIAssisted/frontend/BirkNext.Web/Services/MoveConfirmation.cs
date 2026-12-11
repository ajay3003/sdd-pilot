namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-10 (user: «Its too easy to move steps.. no warning nothing.. it just disappears and moves to somewhere»; «Check if there are more …
/// with same issue»): every move to the other workspace (step, test case, test cases in the wrong place, testplan, scenario, user story or
/// requirement) asks first, says where it goes and how to move it back. One wording rule for all of them.
/// </summary>
public static class MoveConfirmation
{
    public static string Workspace(bool technical) => technical ? "Teknisk testing" : "Manuell testing";

    /// <summary>Asks; true = go on. Without a confirm service (a component test that registers none) the move goes on as before.</summary>
    public static async Task<bool> AskAsync(IServiceProvider services, string title, string message, string confirmText)
    {
        if (services.GetService(typeof(BirkNext.Ui.IConfirmService)) is not BirkNext.Ui.IConfirmService confirm) return true;
        return await confirm.AskAsync(new BirkNext.Ui.ConfirmOptions(title, message, confirmText, "Avbryt"));
    }
}
