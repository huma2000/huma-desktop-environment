# winget manifests

The manifests submitted to [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) for
`winget install Huma2000.HUMADesktopEnvironment`, kept here as sent, one folder per version (the
same path as in winget-pkgs).

For a new version: copy the last version's folder, then change the version, the release's
address and date, the installer's SHA-256 (GitHub lists it with the release) and the MSI's
ProductCode (new in every build). Check with `winget validate --manifest <folder>` and send it
as a pull request to winget-pkgs.
