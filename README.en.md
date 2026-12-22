# NekoOrganize (=^･ω･^=)

[한국어](README.md)

A Windows app for when the same manga piles up as a translated copy, an uncensored copy and the original: it keeps the best copy and moves the rest out of the way.
It decides by **opening the manga and comparing the pictures**, not by name.

## What it does

- **Keeps one copy by priority** — uncensored + translated > uncensored > translated > untranslated. Within the same category it keeps the copy with more pages, then larger pictures, then bigger files.
- **Only the same pictures count as duplicates** — it recognizes the same pages even when the translated text, the censored spots, the resolution or the compression differ.
- **Never removes a complete copy because of an incomplete one** — a book is removed only if its pages are inside the book that stays (90% or more by default). If the uncensored copy has 20 pages and the original has 26, both stay.
- **Moves instead of deleting** — removed books go to the `_nekoorg` holding folder inside the library folder. Check them, then empty it yourself.

## Features at a glance

| Feature | What it does | Where to turn it on |
|---|---|---|
| **Find and clean up duplicates** | Groups books with the same pictures, keeps the best copy and moves the rest to a holding folder | On from the start |
| **Artist folder mode** (experimental) | In each artist folder, gathers the best copy into `완료` (Done) and moves replaced copies to `중복` · `학습` | ⚙ Settings → 📚 Artist folder mode |
| **Sort by language** (experimental) | Reads the speech bubbles and moves Korean books to `번역`, other languages to `미번역\<language>` | ⚙ Settings → 🌐 Sort by language |
| **Merge series** (experimental) | Merges a series split into volumes into one folder, and can undo a merge as recorded | ⚙ Settings → 📚 Merge series |
| **Cover icons** (experimental) | Gives the books in the `완료` folder a folder icon made from their first page, so the cover shows in File Explorer | ⚙ Settings → 🖼 Cover icons |
| **Empty holding folders** | Deletes the checked holding folders in one go (permanent) | 🗑 button, or ⚙ Settings → 🗑 Removed books |

Every feature goes **find → check the list → clean up**. Finding changes nothing, and only the rows you check are handled.

## Install

Download `NekoOrganize-win-Setup.exe` from the [latest release](https://github.com/Nekopantsuu/NekoOrganize/releases/latest) and run it.
When a new version is out, the app tells you and updates with one button.

**If the installer does not start** — it is not code-signed, so Windows may block it.

- If "Windows protected your PC" appears, press [More info] → [Run anyway].
- If nothing appears, your antivirus may be holding it. Allow the file there and run it again.

## How to use

1. Drag **the folder that contains your manga folders** onto one of the four category cards (① uncensored + translated … ④ untranslated). Add the parent folder, not each book folder.
2. Press **✦ Find duplicates!** It only searches — nothing is moved.
3. Review **Keep** and **Remove** in each group. Select a row to see the pages of the two books side by side, including pages that exist only in the book to be removed. Uncheck any row you want to keep.
4. Press **🧹 Clean up** to move the checked books to the holding folder.
5. Check them in **📂 Holding folder**, then delete that folder. To undo, move a book back to where it was (the place is written in `moved.json`).

If you change the folders or the settings after looking at the list, search again before cleaning up.

### How the category is decided

- The category of the folder on the card is the base. If you add a folder inside another one, the inner folder's category covers what is below it.
- A keyword in a folder name below it switches a property on as well. Example: `Title [uncensored]` inside a folder on the untranslated card is treated as uncensored. Such rows are marked with 🏷 in the list.
- Change the keywords under **⚙ Settings → 🏷 Name keywords**. Hover over a category in the list to see which keyword caused it.

### Artist folder mode (experimental)

If you keep each artist in a folder split into `미번역` (untranslated) · `번역` (translated) · `무검열` (uncensored) folders, turn on **⚙ Settings → 📚 Artist folder mode**. It is off by default.

- A **Collection folders** card replaces the category cards. Add the folder that holds your artist folders (for example `hitomi_downloaded`).
- In each artist folder, the best copy of every work is gathered into a `완료` (Done) folder and the replaced copies are moved to a `중복` (Duplicates) folder. Nothing is deleted.
- The order is uncensored + translated > translated > untranslated. A finished NekoManga translation (`…_neko`) of an uncensored copy comes first. Uncensored copies that are not translated yet wait for their translation.
- Copies that NekoManga is still translating, and their originals, are left alone.
- Uncensored and censored copies of the same work are collected in a `학습` (Training) folder, with the page pairs written to `pairs.json` (you can turn this off in Settings).
- Change the version folder names (such as `번역완` or `무삭제`) in Settings.
- Folders placed directly in a collection folder without version folders are listed under **Skipped**. When the leading `[artist]` of the name matches works in exactly one artist folder, that artist folder is shown too (nothing is moved).

### Sort by language (experimental)

To tell translated works apart without opening the pictures, turn on **⚙ Settings → 🌐 Sort by language**. It works only while artist folder mode is on, and it is off by default.

- **[🌐 Sort by language]** reads the speech bubbles on a few pages of every work in the `미번역` · `번역` folders. Sound effects are not read.
- Works read as Korean are listed to go to the `번역` folder, other languages to `미번역\일본어` (Japanese) · `미번역\중국어` (Chinese) · `미번역\영어` (English).
- Nothing moves until you check the list and press **[🌐 Sort by language]** in the bottom bar. Nothing is deleted or overwritten.
- Works with too little or mixed text are marked "check needed" and are not moved.
- The `무검열` folder and works tied to a NekoManga result are left alone.
- The first use downloads the text-reading models (about 450MB). Each work takes a few seconds.

### Merge series (experimental)

To merge a series that was downloaded as separate volumes into one folder, turn on **⚙ Settings → 📚 Merge series**. It works only while artist folder mode is on, and it is off by default.

- **[📚 Find series]** groups books in the same folder that share a title and differ only in the volume mark (`2` · `3`, parts, extras). Translated and untranslated books are grouped separately.
- They are found by name, so they can be wrong. Select a row to see the first pages of each volume and check only the right ones.
- **[📚 Merge series]** moves the pages of the volumes into one folder named after the series. Pages are renamed to volume-page numbers such as `1-001`, `2-001`, and the emptied volume folders are removed. No picture is deleted.
- If two volumes have the same number, or some volumes have the same pictures, the series is left unchecked as "check needed".
- A merged series shows up on the next **[📚 Find series]** as a "Keep (can undo)" row. Check it and press **[📚 Undo series]** to put the pages back into their original volume folders under their original names, as recorded. It is not undone if the pages changed after merging, if something with the same name is back where a volume was, or if NekoManga is translating that folder.
- An undone series is left unchecked as "check needed" on the next search.

### Cover icons (experimental)

To recognize book folders by their cover in File Explorer, turn on **⚙ Settings → 🖼 Cover icons**. It works only while artist folder mode is on, and it is off by default.

- **[🖼 Find covers]** lists the books in each artist's `완료` folder on the **Covers** tab. Select a row to see the current cover and the cover that would be applied.
- **[🖼 Apply covers]** gives the checked books an icon made from the middle square of the first page. Two hidden files (`.cover.ico` and `desktop.ini`) are written into the book folder; the page pictures are left alone.
- **[🖼 Remove covers]** removes only covers made by this app from the checked books. Covers that followed a book into the `중복` or `학습` folder can be removed too.
- Removed files are not deleted but moved to `.nekoorg\covers` inside the artist folder. The app never deletes these copies, so delete them yourself if you do not need them.
- A book whose cover was removed is left unchecked as "check needed" on the next search.
- **Remove the cover before you hide a folder that has one.** If you hide it as it is, the folder may no longer show up in this app or in File Explorer.
- **Covers show only on the PC where they were applied.** According to Microsoft, OneDrive does not upload `desktop.ini`, so even in a synced folder other PCs show a normal folder.
- If an icon does not change right away, press F5 in File Explorer. When a cover is applied **again** because the first page changed, medium icon and tile views may keep the old picture that Windows remembers. Large icon view shows the new cover.
- Folders that already have another icon (a `desktop.ini` of their own) and books tied to a NekoManga result are left alone. If you change the icon through [Properties → Customize] in File Explorer after applying a cover, the app can no longer remove it. In that case, delete the hidden files `.cover.ico` and `desktop.ini` in the folder yourself.
- If you turn artist folder mode off and clean up duplicates in the same folders through the category cards, books with covers are moved to the holding folder with their covers (or deleted, if you chose to delete removed books right away).

## Good to know

- After checking the holding folders you can delete them all with **[🗑 Empty holding folders]**. This is a permanent delete that skips the Recycle Bin (the button is not shown in artist folder mode). To delete right away every time instead of holding, turn on **⚙ Settings → 🗑 Removed books**. It is off by default.
- One manga is **a folder with the page images directly inside** (jpg, png, webp, bmp, gif …). Archives are not handled yet.
- **Editions that differ only in part of each page** (a general and an adult edition, variants that differ only in clothes or expressions) can be treated as the same book, and one of them removed. Check the preview before you empty the holding folder.
- When more than 3 pages exist only in the book to be removed, the row is marked **Needs review** and left unchecked. Look at the preview and decide yourself.
- If a book folder holds other files besides images (video, text, archives), only the images are moved and the rest stays where it is.
- A different scan (other margins or cropping) or a colorized copy may not be recognized as the same book. In that case both stay.
- Books with AVIF/HEIC/JXL pages and books with fewer than 3 picture pages are not judged; they are listed under **Skipped**.
- The first search reads every image and takes a while. Later searches only read what changed (books this app moved while tidying are not read again).

## License

[GNU GPL v3](LICENSE)
