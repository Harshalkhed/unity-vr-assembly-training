# Contributing

Thanks for looking. This is an early-stage, single-maintainer project, so the process is deliberately light.

## Ways to help
- **Report a problem** — open an issue with the Unity version, the SDK version, and (if you can) the report from **VR Assembly SDK > Diagnostics > Export SDK Diagnostics**. It captures the scene's systems, parts, sockets, audit findings and recent console warnings, which is usually enough to reproduce.
- **Try it on a different model or device** and tell us what the setup wizard got wrong — see "Known gaps" in [SDK_REFERENCE.md](SDK_REFERENCE.md).
- **Send a pull request** — small and focused is best. Open an issue first for anything that changes a public API or a serialized asset.

## Running the tests
The tests are Unity EditMode tests in `Assets/VRAssemblySDK/Tests/Editor`.

1. Add the package to your project, then list it under `testables` in `Packages/manifest.json` (Unity only compiles a package's tests if it is listed):
   ```json
   "testables": [ "com.yourcompany.vrassemblysdk" ]
   ```
2. Open **Window > General > Test Runner > EditMode**, or use **VR Assembly SDK > Diagnostics > Run SDK Tests And Export**, which also writes a readable results file.

Please run them before opening a pull request, and add or update a test for the behaviour you change.

## Conventions
- Runtime and editor code stay separate; the core never references an interaction toolkit (see [Architecture-Essentials.md](Architecture-Essentials.md)).
- Authoritative state lives in the session/domain layer; UI and visuals only observe it and issue commands.
- Avoid per-frame allocations and whole-scene scans in interaction hot paths.
- Keep published content versions stable; don't change the meaning of existing learner attempts.

## How this repository is developed
Much of the code was written with AI coding assistants under human direction, using the written specs in this repo (`PRD.md`, `Architecture*.md`) and the workflow notes in [Agents.md](Agents.md). Whatever its origin, every change is expected to pass the tests and be reviewable by a person.

## License
By contributing you agree that your contribution is licensed under the [MIT License](LICENSE).
