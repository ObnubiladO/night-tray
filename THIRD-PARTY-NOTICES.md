# Third-Party Notices

Night Tray is copyright (C) 2026 ObnubiladO and licensed under the GNU General Public License v3.0
(see [LICENSE](LICENSE)).

## kvnxiao/win-nightlight-cli

Night Tray's understanding of Windows' undocumented Night light CloudStore / Bond CompactBinary v1
registry format and the published binary regression test fixtures in
`tests/NightTray.Tests/Fixtures.cs` are based on
[kvnxiao/win-nightlight-cli](https://github.com/kvnxiao/win-nightlight-cli),
which is licensed under the MIT License:

```text
MIT License

Copyright (c) kvnxiao

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## .NET Runtime and Windows Desktop Runtime (Microsoft)

Self-contained release binaries bundle components from the [.NET Runtime](https://github.com/dotnet/runtime)
and [.NET Windows Forms](https://github.com/dotnet/winforms), which are licensed under the MIT License:

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Design Inspirations (No Copied Code)

- **Twinkle Tray** by Xander Frangos — inspiration for the live tray flyout and scroll-wheel interaction model.
- **Microsoft PowerToys (PowerDisplay)** — inspiration for the transient hover-gated low-level mouse wheel hook safety model.
