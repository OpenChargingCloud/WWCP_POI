# Working on WWCP_POI

WWCP/POI shares information about charging infrastructure the way Git shares
code: signed change sets, commits, a history that is a graph, and proofs anyone
can check offline. This repository has its specification and the C# library on
.NET 11. Use English for code, comments, documentation and commit messages.

## Find the right file

| Area | Where |
|---|---|
| Which bytes are hashed and signed, and what a verifier has to refuse | [SPECIFICATION.md](SPECIFICATION.md), the normative text |
| The model as a whole, the APIs, the decisions so far | [README.md](README.md) |
| One entity and its properties | [docs/](docs/README.md) |
| Why the project records its reasons, and how | [RATIONALE.md](RATIONALE.md) |
| What is open | [ROADMAP.md](ROADMAP.md), and "Open" in README.md |
| Identifications, status values and other basics | `WWCP_POI2/` |
| The library | `WWCP_POI3/`: `RoamingNetwork/`, `ChangeSet/`, `History/`, `Proofs/`, `Verifier/`, `Sync/`, `API/`, `WebSocket/` |
| Payments with GNU Taler, apart so that the library does not need them | `WWCP_POI3_EVTaler/`, designed in `concepts/EVTaler.md` |
| Examples that run | [examples/](examples/README.md), their code in `examples/csharp/` |
| Load tests | [WWCP_POI3_LoadTests/](WWCP_POI3_LoadTests/README.md) |

`old/` is the earlier implementation, for reference. Do not extend it.

## The bytes are the protocol

- **An identification is the hash of canonical JSON or CBOR.** A property, its
  order, a number of decimal places or a default written out changes every hash
  above it. Do not touch how something is written unless that is the task.
- **Where the specification does not decide a case, ask** the maintainer instead
  of choosing. What you change in behaviour changes it in the same commit.
- **There are two implementations**, this one and
  [WWCP_POI.TS](https://github.com/OpenChargingCloud/WWCP_POI.TS). They have to
  accept and refuse the same documents. A change of format or of a rule needs
  both, and the specification.
- [WWCPPOIConformanceTests](https://github.com/OpenChargingCloud/WWCPPOIConformanceTests)
  holds both to the same vectors. It also quotes sentences of SPECIFICATION.md
  and of the code word by word, so rewording one can break it.
- **Do not make a red vector green by regenerating it.** Find out first which
  side is wrong. The vectors in `WWCP_POI3_Tests/Vectors/TS/` come from
  WWCP_POI.TS and are not edited here.
- The examples of SPECIFICATION.md section 6 and of README.md are checked by
  `SpecificationVectorsTests` and `ReadmeTests`. Change the text and the test
  together.

## Rules to keep

- **Refuse, do not repair.** A document not written as POI writes it is refused,
  a number a decimal cannot hold is not rounded, and an object that names a
  property twice is no object.
- **Numbers with a fraction are `Decimal`**, never `Double`. Read JSON with
  `POIJSON.Read`, and strings stay strings: no parser may turn one into a time.
- **Entities are immutable.** They change by a change set, signed by the owner of
  everything it changes.
- **URLs are normalized by `WHATWGURL`** before they are hashed, never by
  `Uri.AbsoluteUri`.
- **Merges are deterministic.** Two servers with the same tips have to make the
  same merge commit. No clock, no random value and no order of arrival in there.
- **Texts and numbers do not depend on the culture or the platform.** CI builds
  on Windows and Debian to see that.
- **A verifier says why it refused.** `TryX` methods return an error response.
  They do not throw, whatever the input is. The words of a refusal are compared
  with those of WWCP_POI.TS: do not reword one without need.

## Build and test

This repository does not build alone: its projects reference Hermod, COSE.NET and
DCC.NET as sibling directories, and those need more. The checkouts in
[.github/workflows/ci.yml](.github/workflows/ci.yml) are the complete list. A
checkout of [RoamingHubCLI](https://github.com/OpenChargingCloud/RoamingHubCLI)
with its submodules has them all, with this repository as `libs/WWCP_POI`.

```sh
dotnet test WWCP_POI2_Tests/WWCP_POI2_Tests.csproj --configuration Release
dotnet test WWCP_POI3_Tests/WWCP_POI3_Tests.csproj --configuration Release
```

- Run one class with `--filter "FullyQualifiedName~ChangeSetTests"`.
- CI also builds `WWCP_POI3_LoadTests`, and builds and runs the examples: do so
  too when you change the API of the library.
- If types of MetrologicalCBOR do not match, there are two copies of it in the
  build. Set `MetrologicalCBORProject` as `ci.yml` does.
- The benchmarks are `[Explicit]`. Name the class to run one, and do so before
  and after a change of what a commit costs.
- A new sibling repository goes into the checkouts of `ci.yml` and `nightly.yml`.
- Some tests of peers wait for a second or so, and fail on a busy machine. Run
  them again by themselves before you judge them.
- CI builds against `master` of the other repositories. A red run may come from
  one of them.

## Decisions and the use of AI

This project is funded by NLnet, and says openly where AI took part. It is not a
formality here.

- **The maintainer decides.** Where several designs would work, lay out the
  alternatives and what each would break, and ask.
- Name the agent and its model in a `Co-Authored-By` trailer of every commit it
  wrote part of.
- Decisions of the maintainer are listed with their date in README.md, "Use of
  generative AI". Add one only when it was made, never as your own.
- **A reason rests on something that can be checked**: a clause of a standard, a
  measurement, an incident, a counterexample. "Better maintainability" is none.
- RATIONALE.md also names a `DECISIONS.md`, a `CONTRIBUTING.md` and a
  `commit-msg` hook. They do not exist yet.

## Style

Follow the code around you: framework type names (`String`, `UInt64`,
`Boolean`), parameters in PascalCase, aligned columns, `#region` blocks and XML
documentation. New files start with the AGPL header of the existing ones. Tests
are NUnit with `Assert.That`, named as a sentence: `The_change_set_example_works`.

## Prepare the change

- Add a test that fails without the change. For a new refusal, also test that
  what is still allowed is taken.
- Bring SPECIFICATION.md along for anything on the wire, `docs/` for a property
  of an entity, and README.md for the APIs.
- Say in the commit message what WWCP_POI.TS and WWCPPOIConformanceTests need
  because of it.
- State which checks you ran and which you left out.
