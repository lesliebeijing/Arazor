# Zipster test fixtures

Small archives used only by the Zipster tests.

| File | Origin | Contents |
|---|---|---|
| `Zipster.7z` | Created locally with `py7zr` from the two text files below | `hello.txt` = `hello from 7zip\n` (16 bytes); `docs/guide.md` = `# Zipster 7z fixture\n\nNothing fancy.\n` (37 bytes) |
| `Rar4.rar` | Copied from [SharpCompress test archives](https://github.com/adamhathcock/sharpcompress/tree/master/tests/TestArchives/Archives) (MIT) | `exe/test.exe`, `jpg/test.jpg`, `тест.txt`, directories `exe`, `jpg` |
| `Rar5.rar` | Same SharpCompress fixture directory | `exe/test.exe`, `jpg/test.jpg`, `тест.txt`, directories `exe`, `jpg`, `Empty` |

The RAR files are unchanged copies of the upstream fixtures; see the SharpCompress repository for their original
test licenses and notes. They are used unmodified for read-only listing/extraction tests.
