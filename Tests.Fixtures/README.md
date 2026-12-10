# Assembly analysis test fixtures

These are real compiled DLLs used by loader tests and the in-memory sync-lifecycle
regression. They are not plugins intended for deployment.

- **Dependency** supplies a base type that the test host must not load.
- **Plugin** has an independent plugin, a plugin deriving from that base type,
  and an opt-in leaking plugin that retains its context through a host event.
  The latter exposes `Release` so tests can always unsubscribe in `finally`.
- **Empty** produces a valid managed assembly with no reflected types.

`Fixtures.targets` builds the projects without referencing their assemblies in the
test host and copies their DLLs into `Fixtures/` under each test output directory.
Loader tests copy these into unique temporary directories before deleting or
corrupting dependencies. Do not change the references to normal compile/runtime
references: that would let the default context resolve the private dependency and
invalidate the missing-dependency tests.

The fixtures target the same framework as the tests, work in Debug and Release,
and require no live Dataverse environment.
