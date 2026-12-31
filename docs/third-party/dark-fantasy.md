# Dark Fantasy 32×32 — local artwork record

Author: lygame. Official source: https://lygame.itch.io/dark-fantasy-free-pixel-art-assets
Retrieved: 2026-11-05 (Asia/Shanghai). File: DarkFantasy_Free_Pack.zip, 1.6 MB displayed.
SHA-256: 71D9AF670C3F409BD300CC40E6FCB116CF97A93A8D151239EBD498E25DF4EA9C

The official download flow was Download Now → No thanks, just take me to the downloads → Download.
No login, payment, or restriction bypass was needed. The ZIP contained PNG artwork and technical README files, but no separate license file.

Official page's usage terms, recorded at download:

> Allowed: Use in commercial and non-commercial games.
>
> Not Allowed: Reselling, redistributing, or claiming these assets as your own.

These are custom usage terms, not an open-source or CC0 license. The artwork does not acquire the code's GPL license. This integration is for the user's local personal game. Original PNGs remain in the ignored Assets/YuYuFish/DarkFantasy directory; never publish that directory or the downloaded ZIP in the source repository. Public/default builds exclude the artwork. Review the author's terms or obtain clarification before distributing builds containing it.

## Integration

The adjacent dark-fantasy-manifest.json lists each selected original file and SHA-256. Images are copied unchanged and renamed by UI role. The floor is a 3×3 atlas, sliced in memory into 32×32 cells; images use nearest-neighbor scaling. No character animation is supplied: existing original hero/enemy sprites remain.

Personal build: `dotnet build src/ToolsBox.App/ToolsBox.App.csproj -c Release -p:IncludeYuYuFishArtwork=true`

Public build: leave IncludeYuYuFishArtwork unset or set false. It uses the original procedural scenery. The new game-local palette remains, independently of the host application's light/dark theme. Legacy countdown artwork is controlled separately and is not enabled by this flag.
