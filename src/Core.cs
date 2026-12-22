// Pure logic: data file, search, suggestions, LaTeX. No UI, no Win32. Written for the C# 5 compiler that ships with Windows.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Kontext
{
    public class Category
    {
        public string name { get; set; }
        public string group { get; set; }
        public bool popup { get; set; }
    }

    public class Entry
    {
        public string category { get; set; }
        public string title { get; set; }
        public string text { get; set; }
        public string tex { get; set; }     // optional LaTeX version
        public string keys { get; set; }    // extra words that find this entry, e.g. form labels
        public string note { get; set; }
        public string story { get; set; }   // revision notes, see Story
        public string status { get; set; }  // "" | "check" (sources disagree) | "fill" (missing)
        public bool pin { get; set; }       // shown on Home

        [ScriptIgnore] public bool Live { get; set; } // read from the résumé file, not editable here
        [ScriptIgnore] public bool NeedsYou { get { return status == "check" || status == "fill"; } }
        [ScriptIgnore] public string StatusLabel { get { return status == "fill" ? "FILL IN" : status == "check" ? "CHECK" : ""; } }
        [ScriptIgnore] public string Icon { get { return Icons.For(category); } }
        [ScriptIgnore] public string Shown { get { return Value(false); } }
        [ScriptIgnore] public string OneLine { get { return Regex.Replace(Shown, @"\s+", " ").Trim(); } }
        [ScriptIgnore] public bool IsLong { get { return Shown.Length > 230 || Shown.Count(c => c == '\n') > 3; } }
        [ScriptIgnore] public bool IsLink { get { return Regex.IsMatch(Shown, @"^https?://\S+$"); } }
        public static bool TexOn = true;     // Settings: show LaTeX versions
        [ScriptIgnore] public bool NoTex { get { return !TexOn; } }
        [ScriptIgnore] public bool HasText { get { return Shown.Length > 0; } }

        public string Value(bool latex)
        {
            if (latex) return string.IsNullOrEmpty(tex) ? Tex.Escape(text) : tex;
            return (string.IsNullOrEmpty(text) ? tex : text) ?? "";
        }
    }

    public class JobApp
    {
        public string company { get; set; }
        public string role { get; set; }
        public string status { get; set; }
        public string date { get; set; }
        public string link { get; set; }
        public string next { get; set; }
        public bool active { get; set; }    // fills {company} and {role} in templates
        public JobApp() { company = role = date = link = next = ""; status = "To research"; }
    }

    public class DateItem
    {
        public string date { get; set; }
        public string label { get; set; }
    }

    public class Settings
    {
        public bool suggestions { get; set; }
        public bool rightClick { get; set; }
        public bool tabAccepts { get; set; }
        public string hotkey { get; set; }
        public bool latex { get; set; }
        public string resumePath { get; set; } // optional LaTeX résumé, read only
        public List<string> excluded { get; set; }
        public Settings()
        {
            suggestions = true; rightClick = true; hotkey = "Ctrl+Shift+Space"; latex = true; resumePath = "";
            excluded = new List<string> { "KeePass", "KeePassXC", "1Password", "Bitwarden", "WindowsTerminal", "mstsc" };
        }
    }

    public class Store
    {
        public List<Category> categories { get; set; }
        public List<Entry> entries { get; set; }
        public List<JobApp> applications { get; set; }
        public List<DateItem> dates { get; set; }
        public Settings settings { get; set; }

        [ScriptIgnore] public string FilePath;
        [ScriptIgnore] public List<Entry> Resume = new List<Entry>();
        public const string ResumeCategory = "Résumé source";

        public Store()
        {
            categories = new List<Category>(); entries = new List<Entry>();
            applications = new List<JobApp>(); dates = new List<DateItem>(); settings = new Settings();
        }

        public static Store Load(string path)
        {
            var s = File.Exists(path)
                ? new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Store>(File.ReadAllText(path, Encoding.UTF8))
                : Starter();
            if (s == null || s.categories == null || s.entries == null) throw new InvalidDataException("The file has no categories or entries.");
            s.applications = s.applications ?? new List<JobApp>();
            s.dates = s.dates ?? new List<DateItem>();
            s.settings = s.settings ?? new Settings();
            s.settings.excluded = s.settings.excluded ?? new List<string>();
            s.FilePath = path;
            return s;
        }

        // One record per line, so the file stays hand-editable. The previous version is kept as .bak.
        public void Save()
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            Func<IEnumerable<object>, string> rows = items => "[\n" + string.Join(",\n", items.Select(i => "    " + js.Serialize(i))) + "\n  ]";
            var json = "{\n  \"settings\": " + js.Serialize(settings) + ",\n  \"categories\": " + rows(categories) +
                ",\n  \"dates\": " + rows(dates) + ",\n  \"applications\": " + rows(applications) + ",\n  \"entries\": " + rows(entries) + "\n}\n";
            // Undo the serializer's \\u0026-style escapes for readability; "\\\\" pairs are matched first so real backslashes survive.
            json = Regex.Replace(json, @"\\\\|\\u00(26|27|3c|3e)", m => m.Groups[1].Success ? ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString() : m.Value);
            var dir = Path.GetDirectoryName(FilePath);
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, ".gitignore"), "*\n"); // some people keep their whole user folder in git
            }
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak"); else File.Move(tmp, FilePath);
        }

        // What a new user starts with: categories only. Their own values come from the setup form.
        public static Store Starter()
        {
            var s = new Store();
            foreach (var g in new[] { "Quick fill:Email,Phone,Name & personal,Address,Links,Form answers", "My record:Education,Experience,Projects,Skills", "Write:Bios,Cover letter,Messages" })
                foreach (var n in g.Split(':')[1].Split(',')) s.categories.Add(new Category { name = n, group = g.Split(':')[0], popup = true });
            s.settings.latex = false;
            return s;
        }

        // Fills a new store from the setup form. Whatever was left blank is marked as missing.
        public void SetUp(string name, string email, string phone, string city, string linkedin, string website, string bio)
        {
            Action<string, string, string, string, bool> add = (c, t, v, k, pin) =>
                entries.Add(new Entry { category = c, title = t, text = (v ?? "").Trim(), keys = k, pin = pin, status = string.IsNullOrWhiteSpace(v) ? "fill" : "" });
            var parts = (name ?? "").Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            add("Email", "Main email", email, "email, e-mail, email address, mail, e-mail-adresse, contact email", true);
            add("Phone", "Phone", phone, "phone, phone number, mobile, mobile number, telephone, telefon, telefonnummer, handynummer, contact number", true);
            add("Name & personal", "Full name", name, "name, full name, your name, vollständiger name, candidate name", true);
            // Only a two-word name splits safely; anything longer is left for its owner to fill in.
            add("Name & personal", "First name", parts.Length == 2 ? parts[0] : "", "first name, given name, vorname, forename", false);
            add("Name & personal", "Last name", parts.Length == 2 ? parts[1] : "", "last name, surname, family name, nachname, familienname", false);
            add("Address", "City", city, "city, town, stadt, ort, location, current location, wohnort", true);
            add("Address", "Street address", "", "address, street, street address, address line 1, straße, strasse, adresse, anschrift", false);
            add("Address", "Postal code", "", "zip, zip code, postal code, postcode, pin code, plz, postleitzahl", false);
            add("Address", "Country", "", "country, land, country of residence", false);
            add("Links", "LinkedIn", linkedin, "linkedin, linkedin profile, linkedin url", true);
            add("Links", "Website", website, "portfolio, website, personal website, github, webseite, homepage, url", true);
            add("Bios", "One-line bio", bio, "bio, tagline, headline, about you, short bio, summary, about yourself", true);
            add("Messages", "Follow up", "Hello {company} team,\n\nI applied for the {role} role and would like to ask whether there is any news. I am still very interested.\n\nKind regards" + (string.IsNullOrWhiteSpace(name) ? "" : "\n" + name.Trim()), "follow up", false);
        }

        public IEnumerable<Entry> All { get { return entries.Concat(Resume); } }

        public IEnumerable<Entry> In(string category) { return All.Where(e => e.category == category); }

        public JobApp Active { get { return applications.FirstOrDefault(a => a.active); } }

        // {company} {role} {today}; anything unknown stays visible in [brackets] instead of being guessed.
        public string Fill(string text)
        {
            var a = Active;
            return (text ?? "")
                .Replace("{company}", a == null || string.IsNullOrWhiteSpace(a.company) ? "[company]" : a.company)
                .Replace("{role}", a == null || string.IsNullOrWhiteSpace(a.role) ? "[role]" : a.role)
                .Replace("{today}", DateTime.Now.ToString("dd.MM.yyyy"));
        }
    }

    public static class Search
    {
        static readonly Regex Splitter = new Regex(@"[^\p{L}\p{N}+#]+");
        public static string[] Words(string s) { return Splitter.Split((s ?? "").ToLowerInvariant()).Where(w => w.Length > 0).ToArray(); }

        // Every query word must match somewhere; title beats keys beats category beats body.
        public static int Score(Entry e, string[] query)
        {
            var total = 0;
            var title = Words(e.title); var keys = Words(e.keys); var cat = Words(e.category);
            var body = (e.Shown + " " + e.note + " " + e.story).ToLowerInvariant();
            foreach (var q in query)
            {
                var s = title.Contains(q) ? 60 : keys.Contains(q) ? 50 : title.Any(w => w.StartsWith(q)) ? 40
                    : keys.Any(w => w.StartsWith(q)) ? 30 : cat.Any(w => w.StartsWith(q)) ? 20 : body.Contains(q) ? 10 : 0;
                if (s == 0) return 0;
                total += s;
            }
            return total;
        }

        public static List<Entry> Find(IEnumerable<Entry> entries, string query, int max)
        {
            var q = Words(query);
            if (q.Length == 0) return new List<Entry>();
            return entries.Select(e => new { e, s = Score(e, q) }).Where(x => x.s > 0)
                .OrderByDescending(x => x.s).ThenBy(x => x.e.Shown.Length).Take(max).Select(x => x.e).ToList();
        }

        static readonly HashSet<string> LabelNoise = new HashSet<string>("your you the a an of and or to in is are for enter please required optional field input text type here what e g with this we our as at on it have do".Split(' '));

        // Entries that fit a form label such as "E-mail address *". The label only has to hit title or keys.
        public static List<Entry> ForLabel(IEnumerable<Entry> entries, string label)
        {
            var phrase = " " + string.Join(" ", Words(label)) + " ";
            var words = Words(label).Where(w => !LabelNoise.Contains(w)).Distinct().ToArray();
            if (words.Length == 0 || words.Length > 14) return new List<Entry>();
            return entries.Where(e => e.HasText).Select(e =>
            {
                var s = 0;
                foreach (var key in ((e.keys ?? "") + "," + e.title).Split(','))
                {
                    var kw = Words(key);
                    if (kw.Length == 0) continue;
                    if (phrase.Contains(" " + string.Join(" ", kw) + " ")) s = Math.Max(s, 10 * kw.Length);
                }
                return new { e, s };
            }).Where(x => x.s > 0).OrderByDescending(x => x.s).Take(8).Select(x => x.e).ToList();
        }
    }

    // Revision notes are plain text: "# Heading", "- point", "Q: question", "A: answer", "word: meaning". Easy to write by hand.
    public class Section
    {
        public string Head = "";
        public List<string> Lines = new List<string>();
        public string Text { get { return string.Join("\n", Lines); } }
    }

    public class Quiz { public Entry From; public string Question, Answer; }

    public static class Story
    {
        public static List<Section> Parse(string text)
        {
            var list = new List<Section>();
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("#")) { list.Add(new Section { Head = line.TrimStart('#', ' ') }); continue; }
                if (line == "") continue;
                if (list.Count == 0) list.Add(new Section());
                list.Last().Lines.Add(line);
            }
            return list;
        }

        public static string Part(Entry e, string head) { return Parse(e.story).Where(s => s.Head.Equals(head, StringComparison.OrdinalIgnoreCase)).Select(s => s.Text).FirstOrDefault() ?? ""; }

        // A question without an answer is still worth asking, so it is kept.
        public static List<Quiz> Questions(IEnumerable<Entry> entries)
        {
            var list = new List<Quiz>();
            foreach (var e in entries)
                foreach (var line in Parse(e.story).SelectMany(s => s.Lines))
                    if (line.StartsWith("Q:")) list.Add(new Quiz { From = e, Question = line.Substring(2).Trim(), Answer = "" });
                    else if (line.StartsWith("A:") && list.Count > 0 && list.Last().From == e) list.Last().Answer = (list.Last().Answer + " " + line.Substring(2).Trim()).Trim();
            return list;
        }
    }

    public class Suggestion
    {
        public string Label { get; set; }
        public string Text;
        public int Backspaces; // typed characters to remove first
        public string Key { get; set; }
    }

    // Holds what can be suggested. The typed word is an argument and is never stored here.
    public class Suggester
    {
        readonly List<KeyValuePair<string, int>> vocab; // display form, most used first
        volatile List<Entry> entries = new List<Entry>();

        public Suggester(IEnumerable<string> documents)
        {
            var counts = new Dictionary<string, Dictionary<string, int>>();
            foreach (var doc in documents)
            {
                var prose = Regex.Replace(doc, @"https?://\S+|\S*[/\\@_=]\S*", " ");
                foreach (Match m in Regex.Matches(prose, @"(?<![\p{L}\p{N}])\p{L}[\p{L}]{3,}(?![\p{L}\p{N}])"))
                {
                    var k = m.Value.ToLowerInvariant();
                    Dictionary<string, int> forms;
                    if (!counts.TryGetValue(k, out forms)) counts[k] = forms = new Dictionary<string, int>();
                    int n; forms.TryGetValue(m.Value, out n); forms[m.Value] = n + 1;
                }
            }
            // Lower case wins when it is used at all: "Projects" in a heading should not force a capital.
            vocab = counts.Select(c => new KeyValuePair<string, int>(
                    c.Value.ContainsKey(c.Key) ? c.Key : c.Value.OrderByDescending(f => f.Value).First().Key, c.Value.Values.Sum()))
                .Where(v => v.Value > 1).OrderByDescending(v => v.Value).ToList();
        }

        public int VocabularySize { get { return vocab.Count; } }

        public void SetEntries(Store s)
        {
            var cats = new HashSet<string>(s.categories.Where(c => c.popup).Select(c => c.name));
            entries = s.entries.Where(e => cats.Contains(e.category) && !string.IsNullOrEmpty(e.text) && e.text.Length <= 120
                && !e.text.Contains("\n") && !e.text.Contains("{")).ToList();
        }

        public List<Suggestion> Match(string word, int max)
        {
            var found = new List<Suggestion>();
            if (word == null || word.Length < 3) return found;
            var ci = StringComparison.OrdinalIgnoreCase;
            Action<string> add = text =>
            {
                if (found.Count >= max || text.Equals(word, ci) || found.Any(f => f.Label.Equals(text, ci))) return;
                var keep = text.StartsWith(word, StringComparison.Ordinal);
                found.Add(new Suggestion { Label = text, Text = keep ? text.Substring(word.Length) : text, Backspaces = keep ? 0 : word.Length });
            };
            foreach (var e in entries) if (e.text.StartsWith(word, ci)) add(e.text);
            var words = vocab.Where(v => v.Key.Length >= word.Length + 2 && v.Key.StartsWith(word, ci)).Take(max)
                .Select(v => v.Key == v.Key.ToLowerInvariant() ? word + v.Key.Substring(word.Length) : v.Key).ToList();
            foreach (var w in words.Take(1)) add(w); // the likeliest word first, then values whose form label starts like this
            if (word.Length >= 4)
                foreach (var e in entries)
                    if ((e.keys ?? "").Split(',').Any(k => k.Trim().StartsWith(word, ci))) add(e.text);
            foreach (var w in words.Skip(1)) add(w);
            return found;
        }
    }

    public static class Tex
    {
        public static string Escape(string s)
        {
            var b = new StringBuilder();
            foreach (var c in s ?? "")
                switch (c)
                {
                    case '\\': b.Append(@"\textbackslash{}"); break;
                    case '~': b.Append(@"\textasciitilde{}"); break;
                    case '^': b.Append(@"\textasciicircum{}"); break;
                    case '★': b.Append(@"$\star$"); break;
                    case '→': b.Append(@"$\rightarrow$"); break;
                    case '•': b.Append(@"\textbullet{}"); break;
                    case '–': b.Append("--"); break;
                    case '—': b.Append("---"); break;
                    case '&': case '%': case '$': case '#': case '_': case '{': case '}': b.Append('\\').Append(c); break;
                    default: b.Append(c); break;
                }
            return b.ToString();
        }

        public static string ToPlain(string t)
        {
            const string NL = "\u0001";
            t = Regex.Replace(t.Replace("\r", ""), @"(?m)(?<!\\)%.*$", "");
            t = Regex.Replace(t, @"\n\s*\n", NL);
            t = Regex.Replace(t, @"\\\\(\[[^\]]*\])?", NL);
            t = t.Replace(@"$\star$", "★").Replace(@"\{", "\u0002").Replace(@"\}", "\u0003");
            t = Regex.Replace(t, @"\\(begin|end)\{[^}]*\}", NL);
            t = Regex.Replace(t, @"\\hfill", " | ");
            t = Regex.Replace(t, @"\\quad", " ");
            string before;
            do
            {
                before = t;
                t = Regex.Replace(t, @"\\href\{mailto:[^{}]*\}\{([^{}]*)\}", "$1");
                t = Regex.Replace(t, @"\\href\{([^{}]*)\}\{([^{}]*)\}", "$2 ($1)");
                t = Regex.Replace(t, @"\\section\*?\{([^{}]*)\}", "$1" + NL);
                t = Regex.Replace(t, @"\\resumeItem\{([^{}]*)\}", NL + "• $1" + NL);
                t = Regex.Replace(t, @"\\(textbf|textit|emph|small|texttt)\{([^{}]*)\}", "$2");
            } while (t != before);
            t = Regex.Replace(t, @"\\(small|normalsize|LARGE|large|bfseries)\b", "");
            t = Regex.Replace(t, @"\\([&%$#_])", "$1").Replace("---", "—").Replace("--", "–");
            t = t.Replace("{", "").Replace("}", "").Replace("\u0002", "{").Replace("\u0003", "}");
            t = Regex.Replace(t, @"[ \t\n]+", " ");
            return string.Join("\n", t.Split('\u0001').Select(l => l.Trim()).Where(l => l.Length > 0));
        }

        // Splits a résumé into copyable blocks: one per job/project, or one per section when it has no sub-entries.
        public static List<Entry> Blocks(string source)
        {
            var list = new List<Entry>();
            var body = Regex.Replace(source.Replace("\r", ""), @"(?m)^%.*\n?", "");
            var end = body.IndexOf(@"\end{document}", StringComparison.Ordinal);
            if (end >= 0) body = body.Substring(0, end);
            var heads = Regex.Matches(body, @"\\section\*?\{(.+?)\}[ \t]*\n");
            for (var i = 0; i < heads.Count; i++)
            {
                var start = heads[i].Index + heads[i].Length;
                var stop = i + 1 < heads.Count ? heads[i + 1].Index : body.Length;
                var section = ToPlain(heads[i].Groups[1].Value);
                var content = body.Substring(start, stop - start).Trim('\n', ' ');
                var parts = Regex.Split(content, @"\n\s*\n(?=\\textbf\{)");
                foreach (var part in parts)
                {
                    var name = Regex.Match(part, @"^\\textbf\{((?:[^{}]|\\[{}])*)\}");
                    var titled = parts.Length > 1 && name.Success;
                    list.Add(new Entry
                    {
                        category = Store.ResumeCategory, Live = true, status = "",
                        title = titled ? section + ": " + ToPlain(name.Groups[1].Value) : section,
                        text = ToPlain(part), tex = part.Trim(), keys = "resume cv latex overleaf", note = "Live from your résumé file"
                    });
                }
            }
            return list;
        }
    }

    // Glyphs in Segoe Fluent Icons / Segoe MDL2 Assets, both part of Windows.
    public static class Icons
    {
        static readonly Dictionary<string, string> map = new Dictionary<string, string> {
            { "Home", "\uE80F" }, { "Needs you", "\uE7C1" }, { "Applications", "\uE8FD" }, { "Job check", "\uE9D9" }, { "Prove it", "\uE73E" }, { "Settings", "\uE713" }, { "How to use", "\uE897" },
            { "Email", "\uE715" }, { "Phone", "\uE717" }, { "Name & personal", "\uE77B" }, { "Address", "\uE707" }, { "Links", "\uE71B" }, { "Form answers", "\uE70F" },
            { "Education", "\uE7BE" }, { "Experience", "\uE821" }, { "Projects", "\uE943" }, { "Research papers", "\uE8F1" }, { "Open source", "\uE72D" }, { "Skills", "\uEA80" }, { "Certificates & extras", "\uEB95" },
            { "Bios", "\uE779" }, { "Cover letter", "\uE7C3" }, { "Messages", "\uE8BD" }, { "LaTeX blocks", "\uE8D2" }, { "Résumé source", "\uE8A5" },
            { "Goals", "\uE7C1" }, { "GSoC 2027", "\uE734" }, { "Open questions", "\uE897" }, { "For this field", "\uE945" } };
        public static string For(string name) { string g; return name != null && map.TryGetValue(name, out g) ? g : "\uE8B7"; }
    }

    public static class Guard
    {
        // Returns why a value must not be stored, or null. Kontext keeps no passwords, card numbers or government IDs.
        public static string Refuse(string title, string text)
        {
            title = title ?? ""; text = text ?? "";
            if (Regex.IsMatch(title, @"\b(password|passwort|passcode|pin(?![ -]?code)|cvv|cvc|otp|aadhaa?r|pan (card|number|no)|passport (number|no)|ssn|iban|(credit|debit) card|api key|secret)\b", RegexOptions.IgnoreCase))
                return "The title says this is a password, card, bank or ID detail.";
            foreach (Match m in Regex.Matches(text, @"(?<![\d+])\d(?:[ -]?\d){12,18}(?!\d)"))
                if (Luhn(Regex.Replace(m.Value, @"\D", ""))) return "This looks like a card number.";
            if (Regex.IsMatch(text, @"(?<!\d[ -]?)\b[2-9]\d{3}[ -]\d{4}[ -]\d{4}\b(?![ -]?\d)")) return "This looks like an Aadhaar number.";
            if (Regex.IsMatch(text, @"\b[A-Z]{5}\d{4}[A-Z]\b")) return "This looks like a PAN.";
            if (Regex.IsMatch(text, @"\b[A-Z]\d{7}\b")) return "This looks like a passport number.";
            if (Regex.IsMatch(text, @"\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){3,7}(?: ?[A-Z0-9]{1,3})?\b")) return "This looks like an IBAN.";
            if (Regex.IsMatch(text, @"\b(sk-|ghp_|github_pat_|AKIA)[A-Za-z0-9_-]{12,}")) return "This looks like an API key.";
            return null;
        }

        static bool Luhn(string d)
        {
            var sum = 0;
            for (var i = 0; i < d.Length; i++)
            {
                var n = d[d.Length - 1 - i] - '0';
                if (i % 2 == 1) { n *= 2; if (n > 9) n -= 9; }
                sum += n;
            }
            return sum % 10 == 0;
        }
    }

    public class SkillProof
    {
        public string Skill { get; private set; }
        public bool Claimed; public List<Entry> Entries;
        public List<string> Done, Unfinished; // names of the work

        public SkillProof(string skill, bool claimed, IEnumerable<Entry> entries)
        {
            Skill = skill; Claimed = claimed; Entries = entries.ToList();
            Func<Entry, bool> open = e => e.title.IndexOf("in progress", StringComparison.OrdinalIgnoreCase) >= 0;
            Func<IEnumerable<Entry>, List<string>> names = l => l.Select(e => Regex.Split(e.title, @":| \(| #")[0].Trim()).Distinct().ToList();
            Done = names(Entries.Where(e => !open(e))); Unfinished = names(Entries.Where(open)).Except(Done).ToList();
        }

        public string Where { get { return Done.Count > 0 ? string.Join(", ", Done) : Unfinished.Count > 0 ? "Only in progress: " + string.Join(", ", Unfinished) : "Not named in any of your work"; } }
    }

    public class JobCheck
    {
        public List<string> InResume = new List<string>();
        public List<string> InContext = new List<string>(); // you have it, the résumé doesn't say it
        public List<string> Missing = new List<string>();
        public List<string> Lines = new List<string>();     // language, enrolment, hours, start date

        static readonly string[] Terms = ("Python|Java|JavaScript|TypeScript|C++|C#|Go|Rust|Kotlin|SQL|Bash|MATLAB|R|" +
            "LLM|RAG|LangChain|LangGraph|LlamaIndex|Embeddings|Vector Search|Prompt Engineering|Agentic AI|AI Agents|Tool Calling|MCP|Structured Outputs|OpenAI|Azure OpenAI|Hugging Face|Transformers|Fine-tuning|LoRA|NLP|Computer Vision|OCR|Generative AI|Machine Learning|Deep Learning|PyTorch|TensorFlow|Scikit-learn|Pandas|NumPy|OpenCV|" +
            "FAISS|Qdrant|ChromaDB|Pinecone|pgvector|Elasticsearch|" +
            "FastAPI|Flask|Django|Node.js|Express|Spring|REST|GraphQL|React|Angular|Vue|Next.js|Tailwind|HTML|CSS|" +
            "PostgreSQL|MongoDB|MySQL|SQLite|Redis|Supabase|Kafka|Spark|Databricks|Airflow|MLflow|" +
            "Docker|Kubernetes|Terraform|AWS|Azure|GCP|Linux|Git|GitHub Actions|GitLab|Jenkins|CI/CD|pytest|Unit Tests|Agile|Scrum|Jira|n8n|Power BI|ROS|Embedded|AUTOSAR").Split('|');

        static bool Has(string text, string term)
        {
            // Case matters for one- and two-letter names, or "R" and "Go" match everything.
            return Regex.IsMatch(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(term) + (term.Length > 2 ? "s?" : "") + @"(?![\p{L}\p{N}+#])",
                term.Length <= 2 || Words.Contains(term) ? RegexOptions.None : RegexOptions.IgnoreCase);
        }
        static readonly string[] Words = { "REST", "Spring", "Express", "Spark", "React" }; // also plain English words, so case matters

        // Other names for the same thing. Only true by definition: nothing is guessed.
        static readonly Dictionary<string, string> Same = new Dictionary<string, string> {
            { "MongoDB", "MERN" }, { "Express", "MERN" }, { "React", "MERN" }, { "Node.js", "MERN" }, { "JavaScript", "React|Node.js|MERN" }, { "CSS", "Tailwind" },
            { "PostgreSQL", "Supabase" }, { "Fine-tuning", "Fine-tuned" }, { "Agentic AI", "AI Agent" }, { "RAG", "Retrieval-Augmented Generation" }, { "Git", "PR merged|PRs merged" } };

        public static bool Names(Entry e, string term, bool keys)
        {
            string other; var all = new[] { term }.Concat(Same.TryGetValue(term, out other) ? other.Split('|') : new string[0]).ToList();
            var text = e.title + "\n" + e.text; var labels = keys ? (e.keys ?? "").ToLowerInvariant().Split(',').Select(k => k.Trim()).ToList() : new List<string>();
            return all.Any(t => Has(text, t) || labels.Contains(t.ToLowerInvariant()) || labels.Contains(t.ToLowerInvariant() + "s"));
        }

        // Every skill you claim, with the work that names it. The key "no-map" keeps an entry out of here and of the job check,
        // e.g. a tool that supports Rust projects does not show that you know Rust.
        public static List<SkillProof> Proof(Store store)
        {
            var use = store.entries.Where(e => e.HasText && !(e.keys ?? "").Contains("no-map")).ToList();
            var claims = use.Where(e => e.category == "Skills").Concat(store.Resume.Where(e => Regex.IsMatch(e.title.Split(':')[0], @"\bskills\b", RegexOptions.IgnoreCase))).ToList();
            var work = use.Where(e => new[] { "Projects", "Experience", "Open source", "Research papers" }.Contains(e.category) && !e.title.StartsWith("All ") && !e.title.EndsWith("one line")).ToList();
            return Terms.Where(t => t != "AI Agents") // counted as Agentic AI
                .Select(t => new SkillProof(t, claims.Any(e => Names(e, t, false)), work.Where(e => Names(e, t, true)))).Where(p => p.Claimed || p.Done.Count > 0).ToList();
        }

        public static JobCheck Run(string job, Store store)
        {
            var r = new JobCheck();
            var resume = string.Join("\n", store.Resume.Select(e => e.text));
            var context = string.Join("\n", store.entries.Where(e => !(e.keys ?? "").Contains("no-map")).Select(e => e.title + " " + e.text));
            foreach (var t in Terms.Where(t => Has(job, t)))
                (Has(resume, t) ? r.InResume : Has(context, t) ? r.InContext : r.Missing).Add(t);
            r.Lines = Regex.Split(job, @"\r?\n|(?<=[.!?])\s+").Select(l => l.Trim())
                .Where(l => l.Length > 0 && Regex.IsMatch(l, @"\b(German|Deutsch\w*|Englisch\w*|English|enrol+ed|immatrikuliert|eingeschrieben|Stud(ent|ium)\w*|hours|Stunden|visa|work permit|Arbeitserlaubnis|start date|ab sofort)\b", RegexOptions.IgnoreCase))
                .Take(8).ToList();
            return r;
        }
    }
}
