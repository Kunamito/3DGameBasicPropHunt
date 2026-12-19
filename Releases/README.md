# Windows build

The Windows build is split into parts because GitHub refuses files larger than 100 MB.

1. Download every `PropHunt-Windows.zip.00X` file in this folder.
2. Join them:
   - Windows (cmd): `copy /b PropHunt-Windows.zip.001+PropHunt-Windows.zip.002+PropHunt-Windows.zip.003+PropHunt-Windows.zip.004 PropHunt-Windows.zip`
   - macOS / Linux: `cat PropHunt-Windows.zip.0* > PropHunt-Windows.zip`
   - Or open the `.001` file directly with 7-Zip.
3. Extract `PropHunt-Windows.zip` and run `PropHunt.exe`.

`SHA256SUMS.txt` contains the checksums of each part.
