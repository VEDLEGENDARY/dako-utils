# Third-party notices

The MIT license covers Dako's original code and documentation. The components below retain their respective licenses.

| Component | Copyright or authorship | License |
| --- | --- | --- |
| Markdig | Alexandre Mutel | [BSD-2-Clause](https://licenses.nuget.org/BSD-2-Clause) |
| Core Audio and waveform support via NAudio.Core and NAudio.Wasapi | Mark Heath and contributors | [MIT](https://github.com/naudio/NAudio/blob/v2.2.1/license.txt) |
| iCal.NET | ical-org maintainers and contributors | [MIT](https://licenses.nuget.org/MIT) |
| Noda Time | Jon Skeet and contributors | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| ZXing.Net | Michael Jahn and contributors | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| Windows interop and .NET packages | Microsoft and .NET contributors | [MIT](https://licenses.nuget.org/MIT) |
| Unicode 17.0 Emoji data | © 2025 Unicode, Inc. | [Unicode License v3](src/Dako/Data/Unicode-License.txt) |

The emoji catalog uses Unicode's fully qualified emoji sequences and English names. Windows supplies the glyph artwork through the installed fonts. [Unicode Emoji 17.0 data](https://www.unicode.org/Public/17.0.0/emoji/emoji-test.txt)

The architecture plan cites Vorssaint as a reference for feature behavior and sampling. The changes following that plan use C# and Windows APIs and include no Vorssaint source or artwork.

FFmpeg is a separately supplied executable. Its license and configuration depend on the build the user selected. Dako's lyrics integration is optional and sends the selected song title and artist to LRCLIB when the user opens Lyrics. [FFmpeg legal information](https://ffmpeg.org/legal.html), [LRCLIB API](https://lrclib.net/docs)
