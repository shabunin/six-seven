# Rules of the work

These rules hold for everyone who works on the project: people and AI assistants. How the program is made and where things come from is in [LEGAL.md](LEGAL.md).

## First of all: no decompiling, ever

We do not decompile in any case: not for one detail, not to check something, not "just to look", even if someone allows it. This covers all code that is not ours:

- ETS and its libraries, the libraries of KNX Association, any version of ETS installed anywhere;
- third-party `.etsapp` apps and their libraries;
- the closed parts of WPF and of Windows (PTS, Line Services, PresentationNative, wpfgfx and the rest);
- any other program without open sources.

Not allowed:

- running ILSpy, dnSpy, dotPeek, ildasm, Reflector or similar tools on such assemblies, or writing tools of our own that do the same;
- printing or reading the bodies of their methods (as IL or as C#), also through Mono.Cecil, `System.Reflection.Metadata` or a debugger;
- disassembling machine code (IDA, Ghidra, objdump and the like);
- taking code, descriptions or hints from someone else's decompiling: from the Internet, forums, other repositories;
- using cracked copies of ETS or anything from them.

Allowed:

- **Metadata.** Reading the references of such assemblies, and the names and signatures of types and members: `tools/AppCheck` does this to tell what an app lacks.
- **Automatic replacement of calls in a copy.** `Retarget` changes calls and the flags of types in the unpacked copy of an app, showing the code to no one. Nobody reads the method bodies, and the user's file is not changed.
- **Observation from outside.** What a program writes into files, what devices answer, what the installed WPF draws (`tools/WpfProbe.Real`), which messages and exception stacks come up at run time.

If something cannot be done without looking inside someone else's program, it stays undone. The method throws an exception that tells its name, and the gap is written down in `docs/`.

## Where things may come from

- The documentation and examples of the ETS SDK. Only names and signatures are taken from them (`tools/SdkGen`). The texts of the descriptions are not copied, and the files themselves are not published.
- The specifications of KNX and open descriptions of protocols.
- Microsoft's sources under MIT: WPF (`upstream/wpf`, never edited; the changes are in `src/Presentation/edits`) and System.Drawing.Common. Files taken from there keep their header and are listed in `THIRD-PARTY-NOTICES.txt`.
- Our tiny-knx-go and other code of the author's own.
- Open libraries with compatible licences. LGPL and GPL code is not copied. System libraries (hunspell, for example) may be called at run time if the system has them.

## Language

- Documentation (`README.md`, `LEGAL.md`, `AGENTS.md`, `docs/`), comments in code, XML documentation comments and commit messages are in English.
- Plain, simple English: short sentences, common words, no marketing.
- Text in other languages is fine where it is data: test input, strings that check other alphabets, keyboard layouts.
- Talking with the author may be in any language; what goes into the repository is in English.

## What else we do not do

- We do not bypass licences, keys or checks, and we do not remove or turn off the protection of obfuscators.
- We do not put `input/`, `upstream/` and `artifacts/` into the repository: they hold the documentation of KNX, third-party apps and Microsoft's sources as cloned.
- We do not put real projects into the repository: not their names, not their contents, not the program IDs of manufacturers from them, and no personal data.
