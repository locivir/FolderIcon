# FolderIcon
Program to set an image as the icon for a folder

Supply an BMP, GIF, EXIF, JPG, PNG or TIFF file and the program created an ICO file with multiple sizes icons of the image.
It then sets the ICO file as the icon for the folder in file explorer.

Usage: 
* FolderIcon [/foldertype:\<type\>|none] [/hidden] [/nopng] [/sharpen[:\<amount\>]] "\<filename\>"
* Set supplied image as folder icon for the folder it's in.
* Writes \<name\>.ico next to the image; an existing \<name\>.ico is overwritten.
* The .ico holds 8 sizes (16, 24, 32, 48, 64, 96, 128, 256); the 256 layer is stored as PNG, the others as 32-bit BMP.
* An .ico file (any case of the extension) is used as-is.
* /foldertype: Explorer folder type written to desktop.ini: Pictures (default), Documents, Music, Videos, Generic; `none` leaves FolderType untouched.
* /hidden: mark the generated .ico file Hidden.
* /nopng: store the 256 layer as BMP instead of PNG (larger file, ~410 KB).
* /sharpen[:amount]: sharpen the 16, 24, 32 and 48 px layers (amount in percent, 1-1000, default 200). Luminance only, and only on pixels whose 3x3 neighbourhood is fully opaque; alpha, the anti-aliased edge and see-through areas are never changed, so no fringe appears on light or dark backgrounds. Layers of 64 px and up are unchanged; without the switch the output is identical to 2.1.0.0.
* desktop.ini is updated key by key: existing keys and sections are kept. Icon paths are written relative to the folder.

Usage: 
* FolderIcon /icononly [/hidden] [/nopng] [/sharpen[:\<amount\>]] "\<filename\>"
* Only create the icon.

Usage: 
* FolderIcon /clear [/full] "\<directory\>"
* Reset supplied folder to not use an icon.
* /full: also delete the .ico named in desktop.ini (only when it is an .ico inside that folder), remove the keys FolderIcon writes (IconFile, IconIndex, IconResource, ConfirmFileOp, FolderType, empty Mode/Vid), delete desktop.ini when no other keys remain and then remove the folder's ReadOnly attribute.

Usage: 
* FolderIcon /?
* Show usage. Waits for [Enter] only when run from an interactive console.

Exit codes (errors are written to stderr):

| Code | Meaning |
|------|---------|
| 0 | Success (also `/?`) |
| 1 | Usage error: missing or bad arguments |
| 2 | Input file or directory missing or unreadable |
| 3 | Icon creation failed |
| 4 | Setting the folder icon, writing desktop.ini or clearing failed |
| 5 | Unexpected error |

The program never shows a dialog; it is safe to run unattended (batch, stdin closed).
  
Uses: https://www.codeproject.com/Articles/16178/IconLib-Icons-Unfolded-MultiIcon-and-Windows-Vista

Licence (expect for IconLib): see UNLICENCE file
