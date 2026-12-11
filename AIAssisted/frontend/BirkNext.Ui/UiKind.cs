namespace BirkNext.Ui;

/// <summary>The colour scales of the kit (Designsystemet: accent, neutral, brand, success, danger, warning, info). Never the only carrier of meaning:
/// a coloured element always has text or an accessible name too (WCAG 1.4.1).</summary>
public enum UiColor { Accent, Neutral, Success, Danger, Warning, Info, Brand1 }

/// <summary>Component sizes (Designsystemet sm/md/lg; md is the default).</summary>
public enum UiSize { Sm, Md, Lg }

/// <summary>Button hierarchy (Designsystemet): one primary per view, secondary for the rest, tertiary for quiet actions.</summary>
/// <summary>Primary (one per view), Secondary, Tertiary (quiet); Link = an action that reads as a link inside text or a dense row.</summary>
/// <summary>Plain (2026-12-11): no button chrome — a whole row, card or tab header that its container styles; keeps the kit's focus ring,
/// disabled and busy handling.</summary>
public enum ButtonVariant { Primary, Secondary, Tertiary, Link, Plain }

/// <summary>Alert severity: info and success are announced politely (role=status), warning and danger at once (role=alert).</summary>
public enum AlertSeverity { Info, Success, Warning, Danger }

/// <summary>Chip kinds (Designsystemet): a chip is always interactive — a toggle (filter), a removable active filter, or an action.</summary>
public enum ChipKind { Toggle, Removable, Action }

public enum TagVariant { Default, Outline }

internal static class UiClass
{
    public static string Color(UiColor c) => c switch
    {
        UiColor.Accent => "accent", UiColor.Neutral => "neutral", UiColor.Success => "success", UiColor.Danger => "danger",
        UiColor.Warning => "warning", UiColor.Info => "info", _ => "brand1",
    };

    public static string Size(UiSize s) => s switch { UiSize.Sm => "sm", UiSize.Lg => "lg", _ => "md" };

    public static string Join(params string?[] parts) => string.Join(' ', parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}
