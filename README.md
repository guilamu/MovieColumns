# MovieColumns

Sortable **IMDb** and **Metacritic** columns for your movie files, right in Windows Explorer.

![A movie folder in Explorer, sorted by IMDb rating, with the IMDb, Metacritic and IMDb votes columns](docs/columns.png)

- Works with `.mkv`, `.webm`, `.mp4`, `.m4v`, `.mov` and `.avi` files.
- Recognises movies from the file name, the year and the actual length of the video. Titles in any language listed by IMDb are fine.
- Ratings are refreshed every night. Explorer itself never goes online.
- Your files are never renamed or modified.
- One small program, no dependencies. Free, no account needed for the IMDb column.

## Install

1. Download `MovieColumns.exe` from the [latest release](https://github.com/Guilamu/MovieColumns/releases/latest) and run it.
2. Add your movie folders.
3. Optional: paste a [free OMDb key](https://www.omdbapi.com/apikey.aspx) to get the Metacritic column.
4. Click **Install**, approve the administrator prompt, and let it work for a few minutes.

![The MovieColumns window: movie folders, OMDb key and Install button](docs/window.png)

You need 64-bit Windows 10 or 11, and about 1.5 GB of free space during the first update (300 MB afterwards).

Windows SmartScreen may warn you because the program is not signed: choose *More info*, then *Run anyway*. You can also [build it yourself](#build).

## Use

| To... | Do this |
|---|---|
| Sort by rating | Click the column header |
| Show the columns in a folder | Open MovieColumns, select the folder, *Show the columns*. Or right-click a column header, *More...*, and tick **IMDb**, **Metacritic** or **IMDb votes** |
| Rate a movie you just added | Open MovieColumns, *Save and update*, then press F5 in Explorer. Otherwise it is done the next night |
| See what was recognised | *Recognised movies* opens a spreadsheet; the *Status* column shows what deserves a check |
| Fix a wrong match | *Fix a match* opens a text file. Add a line such as `My Movie (2010).mkv \| tt1375666`, save, then *Save and update* |
| Uninstall | *Uninstall* in the program, or Windows Settings, *Apps* |

File names work best with a title and a year: `Some Movie (2010).mkv`, `Some.Movie.2010.1080p.mkv`. An IMDb id in the name (`{imdb-tt1375666}`) is always trusted. TV episodes (`S01E02`) are ignored.

## Good to know

- **An empty cell** means that the movie was not recognised, or has no score. Many non-English movies have no Metacritic score.
- The columns only know the file name. Two different movies that are both called `movie.mkv` get no rating.
- Programs that run as administrator do not see the ratings.
- **Antivirus:** MovieColumns takes the place of the video property handlers of Windows for your account (see below). Malware sometimes uses the same technique, so a security tool may ask about it.

## Privacy

| Site | When | What is sent |
|---|---|---|
| `datasets.imdbws.com` | Every night (8 MB), and in full once a week or when a new movie is unknown (750 MB) | Nothing about you or your files |
| `www.omdbapi.com` | Only with an OMDb key | Your key and the IMDb ids of your movies |

There is no telemetry. Everything is stored in `%LOCALAPPDATA%\MovieColumns`.

## How it works

`MovieColumns.exe` turns the public IMDb files into a local index (SQLite), matches your files against it, and writes the ratings to a small text file. `moviecolumns.dll`, loaded by Explorer, reads that file.

Windows accepts a single *property handler* per file type, and it is the one that fills in columns such as *Length* or *Frame width*. The DLL therefore wraps the original handler: every request is passed on to it, and the ratings are added on top. For video files, Windows takes the handler from a protected list (`SystemPropertyHandlers`) that even administrators cannot edit, so the usual registration has no effect. The installer redirects the handlers for the current user instead, under `HKCU\Software\Classes\CLSID`.

After installing, the program reads one of your movies the way Explorer does. If the length changed or the rating is missing, it undoes everything.

## Build

You need [MSYS2](https://www.msys2.org) with `mingw-w64-ucrt-x86_64-gcc`. The C# compiler is part of Windows.

```powershell
.\build.ps1 -Gxx C:\msys64\ucrt64\bin\g++.exe
.\tests\run.ps1 -Gxx C:\msys64\ucrt64\bin\g++.exe -Videos D:\Movies
```

The second command checks the file name parser, then compares the DLL with the handlers of Windows on your own videos, without installing anything.

| Path | Contents |
|---|---|
| `src/shell` | The DLL and the declaration of the columns |
| `src/app` | Installer, settings window, index, matching |
| `tests` | Tests |

## Credits and licence

MovieColumns is free software under the [GNU GPL, version 3 or later](LICENSE).

Information courtesy of IMDb (https://www.imdb.com). Used with permission.

The [IMDb files](https://developer.imdb.com/non-commercial-datasets/) are for personal and non-commercial use, under [IMDb's conditions](https://help.imdb.com/article/imdb/general-information/can-i-use-imdb-data-in-my-software/G5JTRESSHJBBHTGX). MovieColumns downloads them to your computer, for your own use, and does not redistribute them. Metacritic scores come from the [OMDb API](https://www.omdbapi.com).

This project is not affiliated with or endorsed by IMDb, Metacritic, OMDb or Microsoft. All trademarks belong to their owners.
