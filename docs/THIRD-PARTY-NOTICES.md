# Third-party notices

Offline OCR uses Tesseract .NET 5.2.0 (Charles Weld, copyright 2012–2020), the Tesseract 5.2.0 engine and Leptonica 1.82.0 native libraries supplied by the NuGet package. Tesseract and its .NET wrapper are Apache-2.0 licensed; Leptonica uses a BSD-style license. See `licenses/Tesseract-DotNet.txt`, `licenses/Tesseract.txt` and `licenses/Leptonica.txt`. The engine requires the separately installed Microsoft Visual C++ 2015–2019 runtime; this runtime is not redistributed by this installer.

Simplified Chinese and English LSTM data are from the Apache-2.0 licensed `tesseract-ocr/tessdata_fast` 4.1.0 release, pinned to commit `65727574dfcd264acbb0c3e07860e4e9e9b22185`. Models are verified by SHA-256 at build time and bundled for offline recognition.

- https://www.nuget.org/packages/Tesseract/5.2.0
- https://github.com/charlesw/tesseract
- https://github.com/tesseract-ocr/tesseract/tree/5.2.0
- https://github.com/DanBloomberg/leptonica/tree/1.82.0
- https://github.com/tesseract-ocr/tessdata_fast/tree/65727574dfcd264acbb0c3e07860e4e9e9b22185

This application uses System.Data.SQLite.Core 1.0.118 and its native interop libraries.
System.Data.SQLite and SQLite are dedicated to the public domain by their authors.
Distribution details and any component-specific notices are available from the upstream project.

- https://system.data.sqlite.org/
- https://www.sqlite.org/copyright.html
- https://www.nuget.org/packages/System.Data.SQLite.Core/1.0.118

WPF, .NET Framework, Windows codecs, and Inno Setup are supplied under their respective vendor terms.

Markdown rendering uses Markdig 0.37.0 under the BSD 2-Clause license. Its .NET Framework dependencies include System.Memory 4.5.5, System.Buffers 4.5.1, System.Runtime.CompilerServices.Unsafe 4.5.3, and System.Numerics.Vectors 4.5.0. License texts and vendor notices are distributed in the `licenses` directory.

- https://github.com/xoofx/markdig/tree/1a1bbecc467a800dd6b39e68825df50309f6065c

The single-area Markdown editor uses AvalonEdit 6.3.1.120 under the MIT license. The license is distributed as `licenses/AvalonEdit.txt`. Its .NET Framework 4.6.2 assembly is used by this .NET Framework 4.8 application.

- https://github.com/icsharpcode/AvalonEdit/tree/862415d51eddc9eac93f462dbc522ffbf929cd52

The installer bundles the Microsoft-signed .NET Framework 4.8 offline redistributable. Its license terms are supplied by Microsoft. Installing the runtime requires Windows administrator approval when the prerequisite is absent.

- https://go.microsoft.com/fwlink/?linkid=2088631
- https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48

Version 0.8.3 replaces the KB4019990 system update packages with application-local, Microsoft-signed D3DCompiler_47 redistributables for x86 and x64. These files are extracted from the official .NET 6.0.36 Windows Desktop runtime archives. Only the filename is restored from D3DCompiler_47_cor3.dll to D3DCompiler_47.dll; the binary bytes, version 10.0.22621.3233, and Microsoft signatures are preserved. The application still targets .NET Framework 4.8. Archive SHA-512 hashes, DLL SHA-256 hashes and Microsoft signatures are checked during the build. See `licenses/D3DCompiler47.txt` for provenance, hashes and applicable Microsoft license references.

- https://github.com/dotnet/wpf/blob/main/Documentation/redistributables.md
- https://learn.microsoft.com/en-us/windows/win32/directx-sdk--august-2009-
- https://dotnet.microsoft.com/en-us/dotnet_library_license.htm

The installer includes the user-contributed Chinese Simplified translation from the Inno Setup 6.5.4 source distribution. Contributor notices are retained in `installer/ChineseSimplified.isl`.

- https://github.com/jrsoftware/issrc/blob/is-6_5_4/Files/Languages/Unofficial/ChineseSimplified.isl

PDF parsing, text extraction, bookmark reading, image decoding and vector path inspection use PdfPig 0.1.9, licensed under Apache-2.0. The application uses its .NET Framework 4.7.1 assemblies. Scanned page images are copied into DOCX but are not OCR processed.

- https://github.com/UglyToad/PdfPig/tree/v0.1.9
- https://www.nuget.org/packages/PdfPig/0.1.9
