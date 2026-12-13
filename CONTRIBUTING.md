# Contributing

Issues and small, focused pull requests are welcome. Slate aims to stay a simple offline Windows whiteboard; changes should keep local files, automatic saving, mouse/stylus support, and a native desktop interface.

Install the .NET 10 SDK. Build with `dotnet build Slate.sln -c Release`, then run the core tests with `dotnet run --project tests/Slate.Tests -c Release`. On Windows, also run `dotnet run --project tests/Slate.Windows.Tests -c Release`. Actual stylus and dialog behaviour needs hands-on Windows testing.

For installers, install NSIS 3.08+ and run `./scripts/Publish.ps1 -Runtime win-x64 -BuildInstaller`. Installer smoke tests are restricted to disposable GitHub Actions Windows runners because they create and remove shortcuts and application registration.

Explain what changed and how you checked it. Include screenshots for visible UI changes where possible. Keep credentials, signing keys, local board files, and generated binaries out of pull requests. Changes to the `.slate` format must keep old boards readable and protect original files before migration.

Contributions are provided under the project's MIT licence. AI assistance is welcome; contributors remain responsible for reviewing and testing their changes.
