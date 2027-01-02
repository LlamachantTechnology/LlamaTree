# Fixtures for the facts a decision can use

One set of files for every test of pull request and running-application facts (`EngineeringFacts…`,
`EngineeringGitHub…` and `EngineeringApplication…` in `tests/LlamaTree.Tests`). Nothing here is real: the
repositories, pull requests, commits and digests are made up, and no file names a person, an account or a folder.

- `v1/` is the set as the first version of each record writes it. A later version of a record gets a folder of its
  own, and this one stays as it is, so that what an earlier LlamaTree kept can still be read, or is refused in words.
- `v1/fixtures.json` lists every file with the record it holds and the fingerprint it must come to. A fingerprint
  that changes means the canonical form changed, which every kept record depends on.
- `v1/refused/` holds files that must not be read, each with the problem it must be refused for.
- `v1/app-spec.booking-overlap.json` is the scenario from the plan for running-application tests, as written there.
