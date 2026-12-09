# NekoOrganize (=^･ω･^=)

[한국어](README.md)

A Windows app for when the same manga piles up as a translated copy, an uncensored copy and the original: it keeps the best copy and moves the rest out of the way.
It decides by **opening the manga and comparing the pictures**, not by name.

## What it does

- **Keeps one copy by priority** — uncensored + translated > uncensored > translated > untranslated. Within the same category it keeps the copy with more pages, then larger pictures, then bigger files.
- **Only the same pictures count as duplicates** — it recognizes the same pages even when the translated text, the censored spots, the resolution or the compression differ.
- **Never removes a complete copy because of an incomplete one** — a book is removed only if its pages are inside the book that stays (90% or more by default). If the uncensored copy has 20 pages and the original has 26, both stay.
- **Moves instead of deleting** — removed books go to the `_nekoorg` holding folder inside the library folder. Check them, then empty it yourself.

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

## Good to know

- One manga is **a folder with the page images directly inside** (jpg, png, webp, bmp, gif …). Archives are not handled yet.
- **Editions that differ only in part of each page** (a general and an adult edition, variants that differ only in clothes or expressions) can be treated as the same book, and one of them removed. Check the preview before you empty the holding folder.
- When more than 3 pages exist only in the book to be removed, the row is marked **Needs review** and left unchecked. Look at the preview and decide yourself.
- If a book folder holds other files besides images (video, text, archives), only the images are moved and the rest stays where it is.
- A different scan (other margins or cropping) or a colorized copy may not be recognized as the same book. In that case both stay.
- Books with AVIF/HEIC/JXL pages and books with fewer than 3 picture pages are not judged; they are listed under **Skipped**.
- The first search reads every image and takes a while. Later searches only read what changed.

## License

[GNU GPL v3](LICENSE)
