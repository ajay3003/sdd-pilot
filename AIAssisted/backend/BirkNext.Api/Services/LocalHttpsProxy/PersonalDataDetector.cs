using System.Text.RegularExpressions;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>
/// Finds personal data in an observed call for API Quality Review's GDPR checks. Reports the kind, where it was found and the field
/// path — never the value. Value detectors are strict (a national identity number must pass the mod-11 checksum; a phone number is
/// recognised only in a field named like one) so ordinary ids and amounts are not reported as people.
/// </summary>
internal static partial class PersonalDataDetector
{
    public const string NationalId = "National identity number";
    public const string Email = "Email address";
    public const string Phone = "Phone number";
    public const string PersonName = "Person name";
    public const string Address = "Postal address";
    public const string BirthDate = "Date of birth";
    public const string Gender = "Gender";
    public const string IpAddress = "IP address";
    public const string Health = "Health information";
    public const string Ethnicity = "Ethnic origin";
    public const string Religion = "Religious or philosophical belief";
    public const string Political = "Political opinion";
    public const string TradeUnion = "Trade union membership";
    public const string SexualOrientation = "Sex life or sexual orientation";
    public const string Biometric = "Genetic or biometric data";
    public const string Criminal = "Criminal convictions or offences";

    /// <summary>GDPR Art. 9 special categories, plus Art. 10 (criminal convictions), which needs the same extra protection.</summary>
    public static bool IsSpecialCategory(string kind) =>
        kind is Health or Ethnicity or Religion or Political or TradeUnion or SexualOrientation or Biometric or Criminal;

    // Field-name hints (lower-case, separators removed). Norwegian and English.
    private static readonly (string Kind, string[] Names)[] FieldNames =
    [
        (PersonName, ["fornavn", "etternavn", "mellomnavn", "fulltnavn", "firstname", "lastname", "middlename", "fullname", "givenname", "familyname", "surname", "personname"]),
        (Address, ["adresse", "gateadresse", "postadresse", "bostedsadresse", "postnummer", "poststed", "address", "streetaddress", "street", "postalcode", "zipcode"]),
        (BirthDate, ["fodselsdato", "fødselsdato", "birthdate", "dateofbirth", "dob", "birthday"]),
        (Gender, ["kjonn", "kjønn", "gender", "sex"]),
        (Phone, ["telefon", "telefonnummer", "mobil", "mobilnummer", "tlf", "phone", "phonenumber", "mobile", "mobilephone"]),
        (Email, ["epost", "e-post", "email", "emailaddress", "mail"]),
        (IpAddress, ["ip", "ipaddress", "clientip", "remoteip"]),
        (NationalId, ["fodselsnummer", "fødselsnummer", "fnr", "dnummer", "personnummer", "nationalidentitynumber", "ssn", "socialsecuritynumber"]),
        (Health, ["diagnose", "diagnosis", "helse", "health", "healthinformation", "medisin", "medication", "medical", "sykdom", "illness", "funksjonsnedsettelse", "disability"]),
        (Ethnicity, ["etnisitet", "ethnicity", "ethnicorigin", "rase", "race"]),
        (Religion, ["religion", "livssyn", "trossamfunn", "belief"]),
        (Political, ["politisktilhorighet", "politicalopinion", "politicalparty", "parti"]),
        (TradeUnion, ["fagforening", "tradeunion", "unionmembership"]),
        (SexualOrientation, ["seksuellorientering", "legning", "sexualorientation"]),
        (Biometric, ["biometri", "biometric", "fingerprint", "genetic", "dna"]),
        (Criminal, ["straffeattest", "domfellelse", "criminalrecord", "conviction", "offence", "offense"]),
    ];

    /// <summary>The personal-data kind a field name suggests, or null.</summary>
    public static string? KindOfField(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var key = Normalize(name);
        foreach (var (kind, names) in FieldNames)
            if (names.Contains(key, StringComparer.Ordinal)) return kind;
        return null;
    }

    /// <summary>The personal-data kind a value proves by itself (checksummed national id, email), or the field's kind when its value fits.</summary>
    public static string? KindOfValue(string? fieldName, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        if (IsNorwegianNationalId(text)) return NationalId;
        if (EmailPatternExact().IsMatch(text)) return Email;
        var fieldKind = KindOfField(fieldName);
        return fieldKind switch
        {
            Phone => PhonePattern().IsMatch(text) ? Phone : null,
            IpAddress => IpPattern().IsMatch(text) ? IpAddress : null,
            NationalId => text.Length >= 6 ? NationalId : null,
            null => null,
            _ => fieldKind,
        };
    }

    /// <summary>Scans free text (a URL, a non-JSON body) for checksummed national ids and email addresses.</summary>
    public static IEnumerable<string> KindsInText(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        var sample = text.Length > 256 * 1024 ? text[..(256 * 1024)] : text;
        if (ElevenDigits().Matches(sample).Any(m => IsNorwegianNationalId(m.Value))) yield return NationalId;
        if (EmailPattern().IsMatch(sample)) yield return Email;
    }

    /// <summary>Norwegian fødselsnummer or D-nummer: 11 digits passing both mod-11 control digits.</summary>
    public static bool IsNorwegianNationalId(string value)
    {
        if (value.Length != 11 || !value.All(char.IsAsciiDigit)) return false;
        var d = value.Select(c => c - '0').ToArray();
        int[] w1 = [3, 7, 6, 1, 8, 9, 4, 5, 2];
        int[] w2 = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];
        var k1 = 11 - w1.Select((w, i) => w * d[i]).Sum() % 11;
        if (k1 == 11) k1 = 0;
        if (k1 == 10 || k1 != d[9]) return false;
        var k2 = 11 - w2.Select((w, i) => w * d[i]).Sum() % 11;
        if (k2 == 11) k2 = 0;
        if (k2 == 10 || k2 != d[10]) return false;
        var day = d[0] * 10 + d[1];
        if (day > 40) day -= 40;   // D-nummer
        var month = d[2] * 10 + d[3];
        if (month > 40) month -= 40; // synthetic test numbers (+40 on month)
        if (month > 80) month -= 80;
        return day is >= 1 and <= 31 && month is >= 1 and <= 12;
    }

    private static string Normalize(string name) => new(name.Where(c => char.IsLetterOrDigit(c)).Select(char.ToLowerInvariant).ToArray());

    [GeneratedRegex(@"^[^@\s""<>]{1,64}@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}$")]
    private static partial Regex EmailPatternExact();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"^\+?[\d\s().-]{8,20}$")]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"^(\d{1,3}\.){3}\d{1,3}$|^[0-9a-fA-F:]{6,}$")]
    private static partial Regex IpPattern();

    [GeneratedRegex(@"(?<!\d)\d{11}(?!\d)")]
    private static partial Regex ElevenDigits();
}

/// <summary>Accumulates how the app treated each personal or protected field of one call, by (location, path, kind, protection).</summary>
internal sealed class FieldProtectionLog
{
    private readonly Dictionary<(string Location, string Path, string? Kind, FieldProtection Protection), int> _counts = new();

    public void Add(string location, string path, string? kind, FieldProtection protection)
    {
        var key = (location, path, kind, protection);
        if (_counts.Count >= 300 && !_counts.ContainsKey(key)) return;
        _counts[key] = _counts.GetValueOrDefault(key) + 1;
    }

    public List<ObservedFieldProtection> ToList() => _counts
        .Select(e => new ObservedFieldProtection(e.Key.Location, e.Key.Path, e.Key.Kind, e.Key.Protection, e.Value))
        .OrderBy(p => p.Location, StringComparer.Ordinal).ThenBy(p => p.Protection).ThenBy(p => p.FieldPath, StringComparer.Ordinal)
        .ToList();
}

/// <summary>Accumulates personal-data findings of one call by (kind, location, path).</summary>
internal sealed class PersonalDataFindings
{
    private readonly Dictionary<(string Kind, string Location, string? Path), int> _counts = new();

    public void Add(string kind, string location, string? path, int count = 1)
    {
        if (_counts.Count >= 200 && !_counts.ContainsKey((kind, location, path))) return;
        _counts[(kind, location, path)] = _counts.GetValueOrDefault((kind, location, path)) + count;
    }

    public List<ObservedPersonalData> ToList() => _counts
        .Select(e => new ObservedPersonalData(e.Key.Kind, e.Key.Location, e.Key.Path, e.Value, PersonalDataDetector.IsSpecialCategory(e.Key.Kind)))
        .OrderByDescending(p => p.SpecialCategory).ThenBy(p => p.Kind, StringComparer.Ordinal).ThenBy(p => p.FieldPath, StringComparer.Ordinal)
        .ToList();
}
