// Small self-check for the core logic. Run with: build.ps1 -Test
using System;
using System.IO;
using System.Linq;
using Kontext;

static class Tests
{
    static int failed, passed;
    static void Check(bool ok, string what) { if (ok) passed++; else { failed++; Console.WriteLine("FAIL  " + what); } }

    static int Main(string[] args)
    {
        var s = new Store();
        s.categories.Add(new Category { name = "Email", group = "Quick fill", popup = true });
        s.categories.Add(new Category { name = "Goals", group = "Plan", popup = false });
        s.entries.Add(new Entry { category = "Email", title = "Main email", text = "jane.doe@example.com", keys = "email, e-mail, mail" });
        s.entries.Add(new Entry { category = "Email", title = "Full name", text = "Jane Doe", keys = "name, full name, your name" });
        s.entries.Add(new Entry { category = "Email", title = "First name", text = "Jane", keys = "first name, given name, vorname" });
        s.entries.Add(new Entry { category = "Goals", title = "Secret plan", text = "Janitor of the month" });
        s.entries.Add(new Entry { category = "Email", title = "Work email", text = "", status = "fill", keys = "email" });

        // search
        Check(Search.Find(s.entries, "mail", 5)[0].title == "Main email", "search finds by key");
        Check(Search.Find(s.entries, "full name", 5)[0].title == "Full name", "search ranks title first");
        Check(Search.Find(s.entries, "main zzz", 5).Count == 0, "search needs every word");
        Check(Search.Find(s.entries, "  ", 5).Count == 0, "empty search is empty");

        // form labels
        Check(Search.ForLabel(s.entries, "E-Mail *")[0].title == "Main email", "label: e-mail");
        Check(Search.ForLabel(s.entries, "Vorname")[0].text == "Jane", "label: German first name");
        Check(Search.ForLabel(s.entries, "Please enter your first name")[0].title == "First name", "label: longest key wins");
        Check(Search.ForLabel(s.entries, "Favourite colour").Count == 0, "label: unknown gives nothing");
        Check(Search.ForLabel(s.entries, "email").All(e => e.HasText), "label: skips empty entries");

        // suggestions
        var sg = new Suggester(new[] { "engineering engineering projects Projects Stuttgart Stuttgart once https://secret.example/engineers" });
        sg.SetEntries(s);
        var m = sg.Match("jan", 3);
        Check(m.Count == 3 && m[0].Label == "jane.doe@example.com" && m[0].Text == "e.doe@example.com" && m[0].Backspaces == 0, "suggest: types only the rest");
        Check(m[1].Label == "Jane Doe" && m[1].Text == "Jane Doe" && m[1].Backspaces == 3, "suggest: fixes case");
        Check(!m.Any(x => x.Label.StartsWith("Janitor")), "suggest: category not in popup stays out");
        Check(sg.Match("emai", 3)[0].Label == "jane.doe@example.com", "suggest: by key");
        Check(sg.Match("Proj", 3)[0].Label == "Projects", "suggest: keeps typed capital");
        Check(sg.Match("stutt", 3)[0].Text == "Stuttgart", "suggest: proper noun");
        Check(sg.Match("ja", 3).Count == 0 && sg.Match("once", 3).Count == 0, "suggest: short or rare words");
        Check(sg.Match("Jane Doe", 3).Count == 0, "suggest: nothing for a finished value");

        s.entries.Add(new Entry { category = "Email", title = "Moving to Stuttgart", text = "Moving soon", keys = "stuttgart move" });
        sg.SetEntries(s);
        Check(sg.Match("stut", 3)[0].Label == "Stuttgart" && sg.Match("stut", 3)[1].Label == "Moving soon", "suggest: the word before the sentence");

        // templates
        Check(s.Fill("Dear {company}") == "Dear [company]", "template: unknown stays visible");
        s.applications.Add(new JobApp { company = "Bosch", role = "AI Werkstudent", active = true });
        Check(s.Fill("{role} at {company}") == "AI Werkstudent at Bosch", "template: filled");

        // LaTeX
        Check(Tex.Escape("R&D 70% C# a_b") == @"R\&D 70\% C\# a\_b", "tex: escape");
        Check(Tex.Escape(@"\") == @"\textbackslash{}", "tex: backslash is not escaped twice");
        const string cv = "\\begin{document}\n%=== X ===\n\\section*{Work}\n\n\\textbf{Dev \\& Ops}\n\\hfill \\textit{2025--2026}\\\\\n\\textit{Acme}\n\\begin{itemize}\n  \\resumeItem{Cut work by 70\\%\n  using \\href{https://x.y}{tools}.}\n\\end{itemize}\n\n\\textbf{Intern}\nB\n\n\\section*{Skills}\n\\textbf{A:} Python\n\\end{document}\n";
        var b = Tex.Blocks(cv);
        Check(b.Count == 3 && b[0].title == "Work: Dev & Ops" && b[1].title == "Work: Intern" && b[2].title == "Skills", "tex: blocks");
        Check(b[0].text == "Dev & Ops | 2025–2026\nAcme\n• Cut work by 70% using tools (https://x.y).", "tex: plain text -> " + b[0].text);
        Check(b[0].Value(true).StartsWith("\\textbf{Dev"), "tex: raw kept");

        // things that must not be stored
        Check(Guard.Refuse("Card", "4111 1111 1111 1111") != null, "guard: card");
        Check(Guard.Refuse("x", "2345 6789 0123") != null, "guard: aadhaar");
        Check(Guard.Refuse("x", "ABCDE1234F") != null, "guard: pan");
        Check(Guard.Refuse("My password", "hunter2") != null, "guard: title");
        Check(Guard.Refuse("x", "DE89 3704 0044 0532 0130 00") != null, "guard: iban");
        Check(Guard.Refuse("Phone", "+91 9876543210") == null && Guard.Refuse("Phone", "919876543210") == null, "guard: phone allowed");
        Check(Guard.Refuse("Shipping PINs", "Springfield, 411001") == null, "guard: postcode allowed");

        // job check
        s.Resume = b;
        s.entries.Add(new Entry { category = "Email", title = "Skill", text = "Docker" });
        var j = JobCheck.Run("We use Python, Docker and Kubernetes. Good German (B2) is required.", s);
        Check(j.InResume.SequenceEqual(new[] { "Python" }) && j.InContext.SequenceEqual(new[] { "Docker" }) && j.Missing.SequenceEqual(new[] { "Kubernetes" }), "job: sorted");
        Check(j.Lines.Count == 1 && j.Lines[0].Contains("B2"), "job: language line");

        // skill map
        var pr = new Store();
        pr.entries.Add(new Entry { category = "Skills", title = "Main", text = "Flask, React, Docker, RAG, REST" });
        pr.entries.Add(new Entry { category = "Skills", title = "Leave out", text = "Kubernetes", keys = "no-map" });
        pr.entries.Add(new Entry { category = "Projects", title = "Tool: short", text = "A Flask tool. The rest is easy to express." });
        pr.entries.Add(new Entry { category = "Projects", title = "Tool: full", text = "Flask and SQLite", note = "Do not claim Docker" });
        pr.entries.Add(new Entry { category = "Projects", title = "Bench (in progress)", text = "RAG" });
        pr.entries.Add(new Entry { category = "Experience", title = "Acme: description", text = "A MERN site", keys = "flask" });
        var proof = JobCheck.Proof(pr).ToDictionary(p => p.Skill);
        Check(proof["Flask"].Done.SequenceEqual(new[] { "Tool", "Acme" }), "proof: work merged by name, keys count");
        Check(proof["React"].Done.Single() == "Acme", "proof: MERN means React");
        pr.Resume.Add(new Entry { category = Store.ResumeCategory, title = "Projects: Verification Skill", text = "Supports Rust" });
        Check(JobCheck.Proof(pr).All(p => p.Skill != "Rust"), "proof: a project title is not a skills section");
        Check(proof["Docker"].Claimed && proof["Docker"].Entries.Count == 0 && proof["REST"].Entries.Count == 0, "proof: notes and plain words are not proof");
        Check(proof["RAG"].Done.Count == 0 && proof["RAG"].Unfinished.Single() == "Bench", "proof: unfinished work is not proof yet");
        Check(!proof["SQLite"].Claimed && !proof.ContainsKey("Kubernetes"), "proof: used but not claimed, no-map left out");

        // revision notes
        var st = new Entry { title = "Fix", story = "# In one line\r\nShort.\n\n# They may ask\nQ: Why?\nA: Because.\nA: Really.\nQ: How?" };
        var qs = Story.Questions(new[] { st, new Entry { title = "None" } });
        Check(Story.Part(st, "in one line") == "Short." && Story.Parse("no heading").Single().Text == "no heading", "story: sections");
        Check(qs.Count == 2 && qs[0].Answer == "Because. Really." && qs[1].Answer == "", "story: questions keep their own answers");
        Check(Search.Find(new[] { st }, "really", 5).Count == 1, "story: searchable");

        // a new user
        var nu = Store.Starter(); nu.SetUp("Ada Lovelace", "ada@example.com", "", "London", "", "", "");
        Check(nu.entries.All(x => nu.categories.Any(c => c.name == x.category)), "starter: categories exist");
        Check(nu.entries.All(x => x.HasText != (x.status == "fill")), "starter: blanks are marked");
        Check(Search.ForLabel(nu.All, "Vorname")[0].text == "Ada" && Search.ForLabel(nu.All, "E-mail address *")[0].text == "ada@example.com", "starter: labels find values");
        nu = Store.Starter(); nu.SetUp("Ada King Lovelace", "", "", "", "", "", "");
        Check(nu.entries.First(x => x.title == "Last name").status == "fill", "starter: a long name is not split by guess");

        // data file round trip
        var dir = Path.Combine(Path.GetTempPath(), "kontext-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            s.FilePath = Path.Combine(dir, "context.json");
            s.entries[0].text = "ä \"q\" <b> & \\u0026 'x'\nline";
            s.Save(); s.Save();
            var back = Store.Load(s.FilePath);
            Check(File.Exists(Path.Combine(dir, ".gitignore")) && back.entries.Count == s.entries.Count && back.entries[0].text == s.entries[0].text, "file: round trip");
            Check(back.Active.company == "Bosch" && File.Exists(s.FilePath + ".bak"), "file: applications and backup");
            File.WriteAllText(s.FilePath, "{ broken");
            var threw = false;
            try { Store.Load(s.FilePath); } catch { threw = true; }
            Check(threw, "file: broken file is reported, not replaced");
        }
        finally { Directory.Delete(dir, true); }

        // real data, when a path is given
        if (args.Length > 0 && File.Exists(args[0]))
        {
            var real = Store.Load(args[0]);
            var names = real.categories.Select(c => c.name).ToList();
            foreach (var e in real.entries)
            {
                Check(names.Contains(e.category), "data: unknown category on " + e.title);
                Check(e.status == "fill" || e.HasText, "data: empty entry " + e.title);
                Check(Guard.Refuse(e.title, e.text) == null, "data: refused value in " + e.title);
            }
            if (args.Length > 1 && File.Exists(args[1])) real.Resume = Tex.Blocks(File.ReadAllText(args[1]));
            foreach (var p in JobCheck.Proof(real)) Console.WriteLine((p.Claimed ? "claimed  " : "unlisted ") + p.Done.Count + "  " + p.Skill + " -> " + p.Where);
            Console.WriteLine("data: " + real.entries.Count + " entries in " + names.Count + " categories");
            if (args.Length > 1 && File.Exists(args[1]))
                Check(Tex.Blocks(File.ReadAllText(args[1])).All(x => x.text.Length > 0 && !x.text.Contains("\\")), "resume: every block has clean plain text");
        }
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }
}
