# SprueGoblin — Claude Code

@AGENTS.md

## Claude-specific

### Where to start

Read [design/plan.md](design/plan.md), find the step marked "next" in the
roadmap in AGENTS.md and work through it. When a step is done, update its
status in both files in the same commit as the last change.

### Skills

Load the matching dotnet-agent-kit skill before working in its area:

- `desktop-mvvm` — Avalonia 12 + CommunityToolkit.Mvvm (read
  `references/avalonia.md` for Avalonia 12 API changes). The skill wires
  services with Generic Host and DI; this project wires them by hand in
  `App.axaml.cs`. Keep it that way.
- `modern-csharp` — C# 14 idioms (within the conventions above)
- `testing` / `tdd` — xUnit v3 tests; parsers, the scanner and kit
  grouping are written test-first
- `native-aot` — the app is published with Native AOT; source-generated
  JSON, `[GeneratedRegex]`, `LibraryImport`, and no reflection.
- `resilience` — retries and timeouts for the calls to the Claude API
- `verify` — before committing a feature: build, tests, vulnerable
  packages, format, diff review
- `build-fix` — when the build or the tests are broken
- `ci-cd` — GitHub Actions workflows

For the Claude enrichment (step 4, parked) also load the `claude-api`
skill for models, structured output, the Batch API and prices, but call
the API through `HttpClient` with source-generated JSON: the official
`Anthropic` package does not work under Native AOT (see AGENTS.md).

### Workflow

- Commit on your own in small, reviewable commits using the message style
  above (write the message to a file and use `git commit -F`). Pushing or
  creating releases still needs the maintainer's go-ahead.
- Until the repository is pushed, amending and reshaping local history is
  fine when it makes the history cleaner (e.g. folding a fix into the
  commit it fixes). Every commit must still build on its own. Once there
  is a shared remote, only add new commits.
- Verify UI changes in the running app (screenshots), including the
  published build.
- Never change anything inside a model library while testing. Start the
  app with `--folder <library> --data <temporary folder>`.
- Calls to the Claude API cost money: show the estimate and get the
  maintainer's go-ahead before any run against a real library.
