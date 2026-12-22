# Kontext

A black Windows app with everything about you in one place, and a fast way to put it into any form, email or editor.
It has no AI and makes no network calls. Your data stays in one file on this PC.

## Run it

Double-click `Kontext.exe`. Closing the window leaves it running next to the clock; right-click that icon to exit.

If the exe is missing, or you changed the code, build it (nothing to install):

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Add `-Test` to run the self-check. Exit Kontext before building.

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
They come from your entries and from words in this repo's `.md` files.

Switch them off at the bottom left of the window, in the tray menu, or in Settings. Off removes the keyboard hook.
Only the current word is held in memory. Nothing you type is saved. Password fields are skipped when the app reports them, and
if a field cannot be read, nothing is shown. Settings has a list of apps to leave alone.

## In the window

- **Home**: days left, one-click copy, and a map of which work uses which skill.
- **Needs you**: values that are missing, and places where your files disagree.
- **Applications**: mark one with "Use in templates" and `{company}` and `{role}` are filled in for you.
- **Job check**: paste a job ad to compare its technical terms with your résumé. It matches words only.
- **Résumé source**: every block of `resume/main.tex`, read live, as plain text or LaTeX. Kontext never writes to that file.

Ctrl+K searches everything.

## Your data

`data/context.json`, ignored by git. **It is not backed up**, so copy it somewhere safe now and then. The previous version is kept as `context.json.bak`.
Do not store passwords, card numbers or government IDs; the editor refuses what it recognises.
The key `no-map` keeps an entry off the map and out of the job check.

## Limits

- Apps running as administrator do not accept input from Kontext.
- Some apps do not report their text cursor. The popup then opens at the mouse, and suggestions stay hidden.
- After editing in Overleaf, copy the new source into `resume/main.tex` so Kontext shows it.
