# Kontext

A black Windows app with everything about you in one place, and a fast way to put it into any form, email or editor.
It has no AI and makes no network calls. Your data stays in one file on this PC.

## Install

Run `KontextSetup.exe`. It installs for your user only, so it needs no administrator rights.
Windows may show "Windows protected your PC" because the file is not signed. If you trust where you got it, choose **More info**, then **Run anyway**.

On first start it asks for the details you type into forms most often. Only your name is needed.
Closing the window leaves Kontext running next to the clock; right-click that icon to exit.
Remove it in Windows Settings, under Installed apps. Your saved entries stay unless you tick the box to delete them.

Needs 64-bit Windows 10 (1903 or later) or Windows 11.

## Build

Uses the C# compiler that comes with Windows, so there is nothing to install. Exit Kontext first.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This makes `Kontext.exe` and `dist\KontextSetup.exe`. Add `-Test` to run the self-check instead.

## Put text into any app

| Do this | What happens |
|---|---|
| **Ctrl+Shift+Space** in a text field | Opens the popup at the cursor |
| **Ctrl+right-click** on a field | The same, with the mouse |
| Type | Searches everything |
| Up / Down | Choose an entry |
| Left / Right, or Tab | Change category |
| **Enter**, or click | Inserts it |
| **Shift+Enter** | Types it key by key, for fields that block paste |
| **Ctrl+L** | Switches between plain text and LaTeX |
| Esc | Closes |

Windows does not let an app add items to the right-click menu inside other programs, so Kontext uses Ctrl+right-click.
Normal right-click is unchanged.

When the app reports the field's label ("E-mail", "Telefonnummer"), the popup opens with matching entries on top.
In an Overleaf tab it starts in LaTeX mode.

Inserting uses the clipboard for under a second, then puts back what you had copied.

## Suggestions while you type

After three letters, up to three suggestions appear under the cursor. **Ctrl+1**, **Ctrl+2** or **Ctrl+3** accepts one, Esc hides them.
They come from your own entries.

Switch them off at the bottom left of the window, in the tray menu, or in Settings. Off removes the keyboard hook.
Only the current word is held in memory. Nothing you type is saved. Password fields are skipped when the app reports them, and
if a field cannot be read, nothing is shown. Settings has a list of apps to leave alone.

## In the window

- **How to use**: the short guide, with a box to practise in.
- **Home**: one question to practise, days left, your next steps, and one-click copy.
- **Prove it**: each skill you claim, with the work that backs it. Skills with no proof come first.
- **Revision notes**: any entry can have notes. The category then shows cards to revise, with questions and hidden answers.
- **Needs you**: values that are missing or need checking.
- **Applications**: mark one with "Use in templates" and `{company}` and `{role}` are filled in for you.
- **Job check**: paste a job ad to compare its technical terms with your résumé. It matches words only.
- **Résumé source**: choose a `.tex` file in Settings to see each block as plain text or LaTeX. Kontext never writes to that file.

Ctrl+K searches everything.

## Your data

Saved in `%APPDATA%\Kontext\context.json`. The previous version is kept as `context.json.bak`.
It is **not backed up** for you: use **Save a backup** in Settings now and then. A backup holds your personal details, so keep it private.
If a `data\context.json` file sits next to `Kontext.exe`, that one is used instead. This is the portable mode.
Do not store passwords, card numbers or government IDs; the editor refuses what it recognises.
The key `no-map` keeps an entry out of the proof list and the job check.

## Limits

- Apps running as administrator do not accept input from Kontext.
- Some apps do not report their text cursor. The popup then opens at the mouse, and suggestions stay hidden.
- After editing in Overleaf, save the new source over your local `.tex` file so Kontext shows it.

## License

[MIT](LICENSE)
