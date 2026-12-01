# Code signing policy

This page describes how AFCMaster Dove releases are built and signed.

## Signing status

`Dove.exe` is currently published **without a code signing certificate**, so Windows SmartScreen may warn on first run ([First run on Windows](README.md#first-run-on-windows)). Code signing is planned: a certificate costs money every year, and the project is collecting support for it ([Support the project](README.md#support-the-project)). This page will be updated when signing starts.

Updates are protected in the meantime: Help → Check for updates installs only a `Dove.exe` whose size and SHA-256 hash match a manifest signed with the maintainer's offline RSA key ([SECURITY.md](SECURITY.md#updates)).

## How releases are built

- Every release is built from the source code in this repository by GitHub Actions ([workflow](.github/workflows/build.yml)), using the C# compiler that ships with Windows.
- The build runs the sample collection as a test before publishing.
- Only binaries produced by that automated build are published on the [Releases](https://github.com/afcmaster/DoveProject/releases) page. Nothing is built on a personal machine.
- The update manifest (`dove-update.txt` and `dove-update.sig`) is signed offline by the maintainer after checking that the published `Dove.exe` is the one the build produced. The private key never goes to GitHub.
- Each binary carries its product name (`AFCMaster Dove`) and version in its file metadata.
- Once signing is enabled, every release will need a manual approval before it is signed.

## Team roles

| Role | Members |
|---|---|
| Committers and reviewers | Anderson Ferreira Carvalho ([afcmaster](https://github.com/afcmaster)) |
| Approvers | Anderson Ferreira Carvalho ([afcmaster](https://github.com/afcmaster)), repository owner |

- Committers may change the source code directly.
- Changes from anyone else arrive as pull requests and must be reviewed by a team member before they are merged.
- Every signing request must be approved by an approver.
- All team members use multi-factor authentication for GitHub and for the signing service.

## Privacy policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

Dove only sends the HTTP requests that the user runs, to the URLs the user chooses. It has no telemetry, analytics, crash reporting, automatic update checks or accounts, and it includes no third-party components. It contacts GitHub only when the user clicks Help → Check for updates, and installs only updates signed with the maintainer's offline key ([SECURITY.md](SECURITY.md#updates)). Details are in the [Terms of Use](TERMS.md), section 4.

## Third-party components

None. Dove uses only the .NET Framework that is part of Windows.

## Reporting a problem

If you think a signed Dove binary was misused, or you found a security problem, please [open an issue](https://github.com/afcmaster/DoveProject/issues).
