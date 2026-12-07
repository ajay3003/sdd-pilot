using System.Text.RegularExpressions;
using BirkNext.TestEvidence;
using R = BirkNext.TestEvidence.DeveloperTestReviewEngine;

namespace BirkNext.Web.Services;

/// <summary>
/// Utviklertestgjennomgang, redesigned 2026-12-07 (user: «Analyze UI» → «go ahead - build it - stylish UI»). Pure helpers for the page:
/// <list type="bullet">
/// <item>Requirement text as a reader sees it: no markdown marks, the requirement id and its first whole sentence; the rest behind «Vis hele kravet»
///   (never cut in the middle of a sentence).</item>
/// <item>One decision control: four everyday choices, each with when to use it, and «Mer» for the two rare ones. Accepting the suggestion is one click
///   with a written rationale; a rationale is asked for only when the reviewer deviates from the suggestion or records a gap or a question.</item>
/// <item>One filter system: the tracks are tabs, the statuses are clickable chips with counts, and a progress bar says how far the review is.</item>
/// <item>The audience: the review lives in Technical Testing, so it opens on «Teknisk vurdering» and never speaks to «deg som manuell tester».</item>
/// </list>
/// </summary>
public static partial class DeveloperReviewPresentation
{
    // ── Readable requirement text ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Markdown marks removed (bold, italics, code, headings, list bullets, quotes, links → their text), whitespace collapsed.</summary>
    public static string Plain(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var s = MarkdownLink().Replace(text, "$1");
        s = LineMarks().Replace(s, "");
        s = s.Replace("**", "", StringComparison.Ordinal).Replace("__", "", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal);
        s = Emphasis().Replace(s, "$1");
        return Spaces().Replace(s, " ").Trim();
    }

    /// <summary>The first whole sentence of <paramref name="text"/> (plain), and whether more follows. A sentence ends at «. », «! » or «? » before a
    /// capital letter or a digit (so «f.eks. » and «kap. 3» do not end it), or at the end of the text. Never shortened inside a sentence.</summary>
    public static (string Lead, bool More) Lead(string? text)
    {
        var plain = Plain(text);
        var end = SentenceEnd().Match(plain);
        if (!end.Success) return (plain, false);
        var lead = plain[..(end.Index + 1)].Trim();
        return (lead, plain.Length > lead.Length);
    }

    /// <summary>A plain paragraph per sentence block (for «Vis hele kravet»).</summary>
    public static string Full(string? text) => Plain(text);

    // ── Decisions ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One choice in the decision control: the status, a short label, when to use it, and whether it is behind «Mer».</summary>
    public sealed record Choice(DevReviewStatus Status, string Label, string UseWhen, bool More);

    /// <summary>The choices in order: the everyday four first, then the two behind «Mer».</summary>
    public static readonly IReadOnlyList<Choice> Choices =
    [
        new(DevReviewStatus.NoFurtherTest, "Dekket", "Utviklertestene kontrollerer det som betyr noe her. Ingen ny test trengs.", false),
        new(DevReviewStatus.TechnicalTestProposed, "Foreslå teknisk test", "Et API-kall, en integrasjon eller en tilgang må kontrolleres mot et ekte miljø.", false),
        new(DevReviewStatus.ManualTestProposed, "Foreslå manuell test", "En bruker må se eller gjøre noe som utviklertestene ikke viser.", false),
        new(DevReviewStatus.NeedsClarification, "Trenger avklaring", "Du kan ikke avgjøre det uten svar fra en utvikler eller fagperson.", false),
        new(DevReviewStatus.PossibleGap, "Mulig dekningshull", "Noe viktig ser ut til å mangle, men det er ikke klart ennå hvilken test som trengs.", true),
        new(DevReviewStatus.NotRelevant, "Ikke relevant", "Gruppen har ingen betydning for testingen (f.eks. intern hjelpekode), eller koblingen til kravet er feil.", true),
    ];

    public static Choice ChoiceOf(DevReviewStatus s) => Choices.FirstOrDefault(c => c.Status == s) ?? new(s, R.StatusLabel(s), "", true);

    /// <summary>The label a status is shown with on a card or a chip (the short choice label; the engine's label for the rest).</summary>
    public static string Label(DevReviewStatus s) => s == DevReviewStatus.NotReviewed ? "Ikke vurdert" : ChoiceOf(s).Label;

    /// <summary>A gap or a question always says why in the reviewer's own words; so does any choice other than the suggestion.</summary>
    public static bool RationaleRequired(DevReviewStatus chosen, DevReviewStatus suggested) =>
        chosen is DevReviewStatus.PossibleGap or DevReviewStatus.NeedsClarification || chosen != suggested;

    /// <summary>The rationale recorded when the suggestion is accepted without own words: the suggestion and what the source shows.</summary>
    public static string AcceptedRationale(DevReviewGroup g)
    {
        var why = Plain(g.NextStep);
        return $"Godtok forslaget «{Label(g.SuggestedStatus)}»." + (why.Length > 0 ? $" {why}" : "");
    }

    /// <summary>The rationale to send: the reviewer's own words, or — only when the suggestion is chosen and no words are required — the accepted one.</summary>
    public static string? RationaleToSend(string typed, DevReviewStatus chosen, DevReviewGroup? g)
    {
        if (typed.Trim().Length >= 3) return typed.Trim();
        if (g is not null && !RationaleRequired(chosen, g.SuggestedStatus) && chosen != DevReviewStatus.NotReviewed) return AcceptedRationale(g);
        return null;
    }

    /// <summary>The rationale prefilled by «Ikke relevant kobling» (the requirement the test names does not concern what it checks).</summary>
    public const string IrrelevantLinkRationale = "Koblingen til kravet er ikke relevant: testene kontrollerer noe annet enn det kravet beskriver.";

    // ── Tone and progress ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static string Tone(DevReviewStatus s) => s switch
    {
        DevReviewStatus.PossibleGap => "warn", DevReviewStatus.NeedsClarification => "info", DevReviewStatus.NotReviewed => "muted",
        DevReviewStatus.ManualTestProposed or DevReviewStatus.TechnicalTestProposed => "accent", _ => "ok",
    };

    public static DevReviewStatus StatusOf(DevReviewPlanGroupState g) => g.Decision?.Status ?? DevReviewStatus.NotReviewed;
    public static DevReviewTrack TrackOf(DevReviewPlanGroupState g) => g.Current?.Track ?? DevReviewTrack.NeedsClassification;

    /// <summary>Decided = any decision other than «Ikke vurdert» that does not need a new review.</summary>
    public static bool Decided(DevReviewPlanGroupState g) => StatusOf(g) != DevReviewStatus.NotReviewed && !g.NeedsReassessment;

    /// <summary>«x av n vurdert» and the percentage for the progress bar.</summary>
    public static (int Done, int Total, int Percent) Progress(IReadOnlyCollection<DevReviewPlanGroupState> groups)
    {
        var done = groups.Count(Decided);
        return (done, groups.Count, groups.Count == 0 ? 0 : (int)Math.Round(100.0 * done / groups.Count));
    }

    /// <summary>The group to open after <paramref name="currentId"/>: the next one in the list still to be decided, wrapping around; null when none.</summary>
    public static string? NextOpen(IReadOnlyList<DevReviewPlanGroupState> shown, string? currentId)
    {
        var start = currentId is null ? -1 : shown.ToList().FindIndex(g => g.Planned.GroupId == currentId);
        for (var i = 1; i <= shown.Count; i++)
        {
            var g = shown[(start + i + shown.Count) % shown.Count];
            if (g.Planned.GroupId != currentId && !Decided(g)) return g.Planned.GroupId;
        }
        return null;
    }

    /// <summary>The track the review opens on: Technical Testing's own (Teknisk vurdering) when it has groups, else the first track with groups.</summary>
    public static DevReviewTrack DefaultTrack(IEnumerable<DevReviewTrack> tracks)
    {
        var present = tracks.ToHashSet();
        foreach (var t in new[] { DevReviewTrack.Technical, DevReviewTrack.Manual, DevReviewTrack.NeedsClassification, DevReviewTrack.SupportingEvidence })
            if (present.Contains(t)) return t;
        return DevReviewTrack.Technical;
    }

    /// <summary>Short tab labels (the engine's labels are written for a manual tester).</summary>
    public static string TrackTab(DevReviewTrack t) => t switch
    {
        DevReviewTrack.Technical => "Teknisk vurdering", DevReviewTrack.Manual => "Brukernær (manuell)", DevReviewTrack.NeedsClassification => "Uklassifisert",
        _ => "Kun støttebevis",
    };

    /// <summary>How strongly the group is tied to a requirement: «Koblet til krav» when a test names a requirement that exists in its module;
    /// «Svak kobling» when the text comes from a requirement by other means; null when the group says nothing about a requirement.</summary>
    public static (string Label, bool Strong)? RequirementLink(DevReviewGroup g) =>
        g.ConfirmedRequirementLinks > 0 ? ($"Koblet til krav ({g.ConfirmedRequirementLinks})", true)
        : g.AboutBasis.Contains("krav", StringComparison.OrdinalIgnoreCase) ? ("Svak kobling til krav", false)
        : null;

    /// <summary>The audience-neutral heading for what the group means (before: «… for deg som manuell tester?»).</summary>
    public const string MeaningHeading = "Hva betyr dette for testingen?";

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")] private static partial Regex MarkdownLink();
    [GeneratedRegex(@"(?m)^\s*(?:#{1,6}\s+|[-*+]\s+|>\s?|\d+\.\s+)")] private static partial Regex LineMarks();
    [GeneratedRegex(@"(?<![\w*])[*_]([^*_\n]+)[*_](?![\w*])")] private static partial Regex Emphasis();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[.!?](?=\s+[A-ZÆØÅ0-9«""])")] private static partial Regex SentenceEnd();
}
