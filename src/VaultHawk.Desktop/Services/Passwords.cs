using System.Security.Cryptography;
using System.Text;

namespace VaultHawk.Services;

/// <summary>How strong a password is: 0 (very weak) to 4 (very strong), with a rough guess of how long it would
/// take to crack offline.</summary>
public sealed record Strength(int Score, double Bits, string Label, string CrackTime)
{
    public string BrushKey => Score switch { <= 1 => "Brush.Danger", 2 => "Brush.Warn", _ => "Brush.Positive" };
}

/// <summary>Password strength estimate. Simple on purpose: character-set entropy, with penalties for common passwords,
/// dictionary words, years, repeats and keyboard runs. Good enough to flag weak passwords; not a zxcvbn replacement.</summary>
public static class PasswordStrength
{
    private static readonly string[] Common =
    [
        "password", "123456", "12345678", "qwerty", "letmein", "welcome", "admin", "iloveyou", "monkey", "dragon",
        "sunshine", "princess", "football", "baseball", "master", "shadow", "abc123", "trustno1", "login", "passw0rd",
        "summer", "winter", "spring", "autumn", "flower", "secret", "guest", "hello", "freedom", "starwars",
    ];

    private static readonly string[] Runs = ["0123456789", "abcdefghijklmnopqrstuvwxyz", "qwertyuiop", "asdfghjkl", "zxcvbnm"];

    public static Strength Rate(string? password)
    {
        if (string.IsNullOrEmpty(password)) return new Strength(0, 0, "Empty", "instantly");
        string p = password;
        string lower = p.ToLowerInvariant();

        int pool = 0;
        if (p.Any(char.IsLower)) pool += 26;
        if (p.Any(char.IsUpper)) pool += 26;
        if (p.Any(char.IsDigit)) pool += 10;
        if (p.Any(c => !char.IsLetterOrDigit(c))) pool += 33;
        double bits = p.Length * Math.Log2(Math.Max(pool, 2));

        // A passphrase made of dictionary words: rate it by word count instead of characters.
        var words = lower.Split(new[] { '-', ' ', '_', '.', '!', '#' }, StringSplitOptions.RemoveEmptyEntries);
        int dictWords = words.Count(w => Wordlist.Contains(w));
        if (dictWords >= 3) bits = Math.Min(bits, dictWords * Math.Log2(Wordlist.Count) + (words.Length - dictWords) * 10 + 6);

        // Penalties
        if (p.Length < 16 && words.Any(w => w.Length >= 4 && Wordlist.Contains(w.TrimEnd('0','1','2','3','4','5','6','7','8','9')))) bits = Math.Min(bits, 45);
        if (Common.Any(c => lower.Contains(c))) bits = Math.Min(bits, 18 + (p.Length - 8) * 2);
        if (System.Text.RegularExpressions.Regex.IsMatch(p, @"(19|20)\d\d")) bits -= 8;
        if (System.Text.RegularExpressions.Regex.IsMatch(p, @"(.)\1\1")) bits -= 8;
        foreach (var run in Runs)
            for (int i = 0; i + 4 <= run.Length; i++)
                if (lower.Contains(run.Substring(i, 4))) { bits -= 10; break; }
        // A single capitalized word with a number and symbol on the end ("Pinecrest2019!") is a very common pattern.
        if (System.Text.RegularExpressions.Regex.IsMatch(p, @"^[A-Z]?[a-z]{3,}[#!@$%&*-]?[A-Za-z]*\d{1,4}[!@#$%&*]?$")) bits = Math.Min(bits, 34);
        if (p.Length < 8) bits = Math.Min(bits, p.Length * 3.5);
        bits = Math.Max(bits, 0);

        int score = bits switch { < 28 => 0, < 40 => 1, < 60 => 2, < 80 => 3, _ => 4 };
        string label = score switch { 0 => "Very weak", 1 => "Weak", 2 => "Fair", 3 => "Strong", _ => "Very strong" };
        return new Strength(score, bits, label, CrackTime(bits));
    }

    /// <summary>Time to try half the guesses at ten billion guesses a second (a fast offline attack).</summary>
    public static string CrackTime(double bits)
    {
        double seconds = Math.Pow(2, bits - 1) / 1e10;
        if (seconds < 1) return "instantly";
        if (seconds < 60) return $"{seconds:0} seconds";
        if (seconds < 3600) return $"{seconds / 60:0} minutes";
        if (seconds < 86400) return $"{seconds / 3600:0} hours";
        if (seconds < 86400 * 365) return $"{seconds / 86400:0} days";
        double years = seconds / (86400 * 365.25);
        if (years < 1000) return $"{years:0} years";
        if (years < 1e6) return $"{years / 1000:0} thousand years";
        if (years < 1e9) return $"{years / 1e6:0} million years";
        return "centuries upon centuries";
    }
}

public enum GeneratorMode { Password, Passphrase, Pin }

/// <summary>Options for <see cref="PasswordGenerator"/>. Defaults match what most sites accept.</summary>
public sealed class GeneratorOptions
{
    public GeneratorMode Mode { get; set; } = GeneratorMode.Password;
    public int Length { get; set; } = 20;
    public bool Upper { get; set; } = true;
    public bool Lower { get; set; } = true;
    public bool Digits { get; set; } = true;
    public bool Symbols { get; set; } = true;
    /// <summary>Leave out characters that look alike: I l 1 O 0.</summary>
    public bool AvoidAmbiguous { get; set; }
    public int Words { get; set; } = 5;
    public string Separator { get; set; } = "-";
    public bool Capitalize { get; set; } = true;
    public bool IncludeNumber { get; set; } = true;
    public int PinLength { get; set; } = 6;
}

/// <summary>Generates passwords, passphrases and PINs with the operating system's cryptographic random number generator.</summary>
public static class PasswordGenerator
{
    public const string UpperSet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    public const string LowerSet = "abcdefghijklmnopqrstuvwxyz";
    public const string DigitSet = "0123456789";
    public const string SymbolSet = "!@#$%^&*-_+=?";
    private const string Ambiguous = "Il1O0o";

    public static string Generate(GeneratorOptions o) => o.Mode switch
    {
        GeneratorMode.Passphrase => Passphrase(o),
        GeneratorMode.Pin => Pin(Math.Clamp(o.PinLength, 4, 12)),
        _ => Password(o),
    };

    private static string Filter(string set, bool avoid) => avoid ? new string(set.Where(c => !Ambiguous.Contains(c)).ToArray()) : set;

    public static string Password(GeneratorOptions o)
    {
        var sets = new List<string>();
        if (o.Upper) sets.Add(Filter(UpperSet, o.AvoidAmbiguous));
        if (o.Lower) sets.Add(Filter(LowerSet, o.AvoidAmbiguous));
        if (o.Digits) sets.Add(Filter(DigitSet, o.AvoidAmbiguous));
        if (o.Symbols) sets.Add(SymbolSet);
        if (sets.Count == 0) sets.Add(Filter(LowerSet, o.AvoidAmbiguous));
        int length = Math.Clamp(o.Length, Math.Max(4, sets.Count), 128);

        // One character from every chosen set, the rest from all of them, then shuffle.
        var chars = sets.Select(s => s[RandomNumberGenerator.GetInt32(s.Length)]).ToList();
        string all = string.Concat(sets);
        while (chars.Count < length) chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        for (int i = chars.Count - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars.ToArray());
    }

    public static string Passphrase(GeneratorOptions o)
    {
        int count = Math.Clamp(o.Words, 3, 12);
        var words = new List<string>();
        for (int i = 0; i < count; i++)
        {
            string w = Wordlist.Words[RandomNumberGenerator.GetInt32(Wordlist.Count)];
            words.Add(o.Capitalize ? char.ToUpperInvariant(w[0]) + w[1..] : w);
        }
        if (o.IncludeNumber)
        {
            int at = RandomNumberGenerator.GetInt32(count);
            words[at] += RandomNumberGenerator.GetInt32(10).ToString();
        }
        return string.Join(o.Separator, words);
    }

    public static string Pin(int length)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < length; i++) sb.Append((char)('0' + RandomNumberGenerator.GetInt32(10)));
        return sb.ToString();
    }

    /// <summary>The real entropy of what the options produce (not an estimate of one result).</summary>
    public static double Bits(GeneratorOptions o)
    {
        switch (o.Mode)
        {
            case GeneratorMode.Passphrase:
                double b = Math.Clamp(o.Words, 3, 12) * Math.Log2(Wordlist.Count);
                if (o.IncludeNumber) b += Math.Log2(10 * Math.Clamp(o.Words, 3, 12));
                return b;
            case GeneratorMode.Pin:
                return Math.Clamp(o.PinLength, 4, 12) * Math.Log2(10);
            default:
                int pool = (o.Upper ? Filter(UpperSet, o.AvoidAmbiguous).Length : 0) + (o.Lower ? Filter(LowerSet, o.AvoidAmbiguous).Length : 0)
                           + (o.Digits ? Filter(DigitSet, o.AvoidAmbiguous).Length : 0) + (o.Symbols ? SymbolSet.Length : 0);
                if (pool == 0) pool = 26;
                return Math.Clamp(o.Length, 4, 128) * Math.Log2(pool);
        }
    }
}

/// <summary>Short, common, easy-to-type English words for passphrases (551 words, a little over 9 bits each).</summary>
public static class Wordlist
{
    public static readonly string[] Words =
    """
    able acorn actor adapt admit adobe agent agree alarm album alert alley alpha amber amply angle ankle apple apron arena
    argue arrow aside atlas audio audit autumn avoid awake award badge baker balmy banjo barge basil basin batch beach beard
    beast bench berry bingo birch bison blank blaze blend bliss block bloom blush board bonus booth boxer brave bread brick
    bride brief brisk broom brush buddy bugle built bunch cabin cable cacao camel candy canoe canal cargo carol carry cedar
    chalk charm chart chase cheek chess chief chime choir chord cider cinch civic claim clamp clash clay clerk cliff climb
    cloak clock cloud clove coach coast cobra cocoa comet coral couch cover crane crate cream creek crisp crown crumb crust
    cubic curve cycle daily daisy dance dealt decal decoy delta denim depot depth diary diner disco ditch diver dizzy dodge
    donor donut dough draft drama dream dress drift drill drink drive drone dusty eagle early earth easel ebony elbow elder
    elect elm ember empty enjoy entry equal error essay event exact exile extra fable facet faith false fancy feast fence
    ferry fetch fever fiber field fiery final flame flash fleet flint float flock flora flute focus foggy forge forty forum
    fossil frame fresh frost fruit fudge gauge gecko giant given glade glass gleam glide globe glove goose grain grand grape
    graph grass gravy great green grill grove guard guess guide habit happy harbor haste hatch haven hazel heart hedge heron
    hiker hinge hobby honey hotel house humid husky igloo image inbox index ivory jelly jewel joint jolly judge juice jumbo
    kayak kebab kettle khaki kiosk kitten knack knife koala label ladle lake lance lapel laser latch lava layer leafy lemon
    level lever light lilac linen llama lobby lodge lofty logic lotus lucky lunar lunch lyric macro magic major mango manor
    maple march marsh mason match medal melon mercy merit metal meter midst mimic minor mirth mocha model molar money
    month moose mossy motor mound mouse movie mural music nacho naval nectar nerve never niche ninja noble north notch novel
    nudge oasis ocean olive omega onion opera orbit order otter ought ounce outer oxide ozone paddle panda panel paper parka
    party pasta patch pause peach pearl pedal penny perch piano pilot pinch pixel pizza plaid plank plaza plume plush poem
    polar polka pond porch posse pouch pound prism prize proud prune pulse punch puppy quail quart queen quest quick quiet
    quilt quota radar radio rainy rally ranch range raven razor ready realm rebel relay remix ridge rifle rinse river roast
    robin rocky rodeo rose rover royal ruby rumba rural rusty saddle salad salsa sandy satin sauce scale scarf scout scrub
    shade shake shark shelf shell shiny shore silky siren skate sleek slope smile smoky snack snowy sofa solar sonic spark
    spice spine spoon sport spray squid stack stage stamp steam steel stern stone storm story stove straw sugar suite sunny
    swamp swift swing syrup table taco talon tango tasty teapot tempo tenth thorn tiger timer toast token topaz torch tower
    trail train treat trend tribe trick tulip tunic tutor twine ultra umbra uncle union unity urban usher valid valve vapor
    vault velvet venue verse vivid vocal voter wafer wagon waltz watch water whale wheat wheel whisk widow windy wired witty
    woken woman world woven yacht yeast yield young zebra zesty zippy zonal
    """.Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();

    private static readonly HashSet<string> Set = new(Words);

    public static int Count => Words.Length;

    public static bool Contains(string word) => Set.Contains(word);
}
