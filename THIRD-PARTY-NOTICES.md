# Third-party notices

The release ZIP of the patch tool contains the following third-party components.

## Noto Serif CJK JP (font)

- File: `data/NotoSerifCJKjp-Regular.otf` (unmodified, Noto Serif CJK version 2.003)
- Source: https://github.com/notofonts/noto-cjk (tag `Serif2.003`, commit `9b0f1436e455d902de067a2501422e5dc71ad16b`)
- SHA-256: `D9854C7A8EF170B5A7932558856FD64EB8DE0B007CD823FED6F9F514AD2803D3`
- Copyright: © 2017-2024 Adobe (http://www.adobe.com/). Noto is a trademark of Google Inc.
- License: SIL Open Font License, Version 1.1 — see `licenses/NotoSerifCJK-OFL.txt`
  (also available at https://openfontlicense.org/)

The game loads its font from a fixed file name, so the patch tool copies this font into the game
folder under the name `NotoSerifCJKsc-Regular.otf`. The font data itself is not modified.

## .NET runtime and Windows Forms

The patch tool is published as a self-contained executable, which bundles the .NET runtime
(Microsoft.NETCore.App) and Windows Forms (Microsoft.WindowsDesktop.App).

- Copyright (c) .NET Foundation and Contributors
- License: MIT — see `licenses/dotnet-LICENSE.txt` (both runtime packs ship this same license text)
- Third-party notices of the .NET runtime: `licenses/dotnet-THIRD-PARTY-NOTICES.txt`
- Sources: https://github.com/dotnet/runtime , https://github.com/dotnet/winforms
