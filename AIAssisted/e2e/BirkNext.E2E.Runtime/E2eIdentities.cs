using System.Text;
using System.Text.Json.Serialization;

namespace BirkNext.E2E.Runtime;

/// <summary>
/// A named identity in <c>testdata/qa.json</c> besides the primary test account (for example <c>testbruker-begrenset</c>, a user without access to
/// Kode 6/7 children). <see cref="Account"/> is its sign-in name; its password is never in a file, only in the variable
/// <see cref="E2eIdentities.PasswordVariable"/> names (from the variable group).
/// </summary>
public sealed record E2eIdentityEntry(string Account, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null);

/// <summary>
/// The naming rules of identities. The primary identity (the test account, <c>testbruker01</c>) keeps <c>E2E_TEST_PASSWORD</c>; any other is
/// <c>E2E_TEST_PASSWORD_&lt;NAME&gt;</c>, the name in upper case with everything but letters and digits turned into «_»
/// (<c>testbruker-begrenset</c> → <c>E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET</c>).
/// </summary>
public static class E2eIdentities
{
    public const string PrimaryPasswordVariable = "E2E_TEST_PASSWORD";
    public const string PasswordVariablePrefix = "E2E_TEST_PASSWORD_";

    /// <summary>A valid identity name: 3–40 lower-case letters, digits and «-», starting with a letter.</summary>
    public static bool IsValidName(string? name) =>
        name is { Length: >= 3 and <= 40 } && char.IsAsciiLetterLower(name[0]) && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    public static string PasswordVariable(string name)
    {
        var builder = new StringBuilder(PasswordVariablePrefix);
        foreach (var c in name.Trim()) builder.Append(char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_');
        return builder.ToString();
    }

    /// <summary>True when <paramref name="name"/> is the primary test account (its local part, e.g. «testbruker01» of testbruker01@…).</summary>
    public static bool IsPrimary(string name, E2eTarget target)
    {
        var account = target.TestAccount ?? "";
        var local = account.Contains('@') ? account[..account.IndexOf('@')] : account;
        return string.Equals(name.Trim(), local, StringComparison.OrdinalIgnoreCase) || string.Equals(name.Trim(), account, StringComparison.OrdinalIgnoreCase);
    }
}
