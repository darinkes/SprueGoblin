# SprueGoblin — Claude Code

@AGENTS.md

## Claude-specific

### Skills

Load the matching dotnet-agent-kit skill before working in its area:

- `desktop-mvvm` — Avalonia 12 + CommunityToolkit.Mvvm (read
  `references/avalonia.md` for Avalonia 12 API changes). The skill wires
  services with Generic Host and DI; this project wires them by hand in
  `App.axaml.cs`, as a sibling app does. Keep it that way.
- `native-aot` — anything touching reflection, JSON, P/Invoke, a new
  NuGet package or publishing
- `modern-csharp` — C# 14 idioms (within the conventions above)
- `testing` / `tdd` — xUnit v3 tests; parsers, the scanner and kit
  grouping are written test-first
- `resilience` — retries and timeouts for the calls to the Claude API
- `verify` — before committing a feature: build, tests, vulnerable
  packages, format, diff review
- `build-fix` — when the build or the tests are broken
- `ci-cd` — GitHub Actions workflows

For the Claude enrichment (step 4) also load the `claude-api` skill for
the wire format, models, prices and the Batch API. It recommends the
official SDK; that does not work here (see Gotchas in AGENTS.md), so use
its cURL reference for the request and response shapes.

### Workflow

- Commit on your own in small, reviewable commits using the message style
  above (write the message to a file and use `git commit -F`). Pushing or
  creating releases still needs the maintainer's go-ahead.
- Verify UI changes in the running app (screenshots), including the AOT build.
- Never change anything inside a model library while testing. Start the
  app with `--folder <library> --data <temporary folder>`.
- Calls to the Claude API cost money: show the estimate and get the
  maintainer's go-ahead before any run against a real library.
