# How the program is made

SixSeven is written anew, in a clean-room way. This file says where things come from and what was not done. It describes the method; it is not a legal opinion. The project is under the [MIT License](LICENSE).

## What it is made from

| Source | How it is used |
|---|---|
| The help of the ETS6 SDK (`.chm`) and the SDK examples, from the page [Documentation & Demos](https://support.knx.org/hc/en-us/articles/7588568212626-Documentation-Demos) of KNX Association | Only the names and signatures of types and members, which compatibility needs. `tools/SdkGen` takes them out; the texts of the descriptions are not copied. The help and the examples themselves are not in the repository |
| The sources of WPF by Microsoft (MIT) | Cloned into `upstream/wpf`, not part of the repository. The changes lie in `src/Presentation/edits`, together with the lines they replace, and are made on the way to the compiler (`tools/WpfSources`). Microsoft's headers are kept, see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) |
| System.Drawing.Common by Microsoft (MIT) | The built assembly. `tools/DrawingPatch` sends its calls of Windows functions to our library |
| tiny-knx-go (MIT, grown out of knx-go) | The author's own library in Go: the bus, downloads into devices, reading projects, KNX Secure. The engine in C# follows it |
| Observation | What ETS itself wrote into project files (for example the memory images after a download, which ours were compared with byte by byte), what real devices in the author's lab answer, what the WPF installed on the machine draws (`tools/WpfProbe.Real`) |
| Open libraries | Avalonia, SkiaSharp, HarfBuzzSharp, Jint, Acornima, Mono.Cecil and packages of .NET, under their licences |

## What was not done

The rules of the project forbid decompiling in any case, see [AGENTS.md](AGENTS.md).

- The libraries of ETS and of KNX Association were not decompiled. Nothing was taken out of an installed ETS or taken apart. Extended Copy is written anew from the description of what it does; ETS has no separate app for it.
- The code of third-party `.etsapp` apps was not read. `tools/AppCheck` looks only at the references of their assemblies, that is the names of the types and members they use. Faults were found by messages and exception stacks at run time.
- The closed parts of WPF were not decompiled: PTS, Line Services and the rest of PresentationNative and wpfgfx. They are written anew from the open managed interface that calls them, and from what comes out on the screen.
- Licences and keys were not bypassed. FunctionTest does not run: the key to its Xceed library seems to come from ETS itself, and it was not faked.
- No LGPL or GPL code was copied. System libraries, such as hunspell for spell checking, are called at run time if the system has them, and are not shipped with the program.

## What has to be said plainly

- **Retarget.** So that an app built for .NET Framework runs on .NET 10, the host unpacks the `.etsapp` into a cache and, in that copy, automatically replaces the calls that .NET carries out differently with calls of ours (`src/App/SixSeven.Host/Retarget.cs`). The user's `.etsapp` file is not changed.
- **Protected libraries.** What an obfuscator has done to a library of an app stays as it is. If .NET does not load such a library, or its protection stops, the app does not open here.
- **Two fixed texts.** ETS makes its keys from a password together with a fixed text. There is one for keyrings (`src/Core/SixSeven.Bus/Keyring.cs`) and one for protected projects (`src/Core/SixSeven.Core/ProtectedZip.cs`). KNX Association describes the first on its support pages ("Keyring File Format"). For the second we know of no document of KNX. Open programs for KNX have it too, xknxproject for example, and it came into this program without a note of its source. No code was taken from them. Without the password of a project the text opens nothing.
- **What is in the repository.** Of the SDK, only names and signatures: without them, apps for ETS cannot work with this program. The implementation is our own everywhere.
- **The project that comes with the program.** The author has made it with ETS for trying out virtual devices, with the products of KNX Virtual (`src/Apps/VirtualDevices/projects`). It is no real installation. In it are the data of these products and the master data of KNX, as ETS puts them into every project. They belong to KNX Association, see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). The signatures of ETS were taken out, and so was its log with the name of the user. What KNX Association has put into the data of its products is as it was, also the marks of their registration.
- **Trademarks.** KNX and ETS belong to KNX Association. This project is not affiliated with it or endorsed by it.
- **What is not published.** The documentation and examples of KNX, third-party apps from `input/` and real projects are not in the repository (`.gitignore`). Tests that need real projects are skipped without them.
- **Who wrote the code.** The code was written by the AI assistant Claude (Anthropic) at the author's requests; its commits carry `Co-Authored-By`.
- **Where the history begins.** The program was made in a private repository before. The public one begins with version 0.0.1.
