# C# workflow entry points

[W03 #344](https://github.com/andregoepel/andregoepel-dev/issues/344) connects the C# commands in
`producer/` to three workflows of this repository:

| Workflow | Command | Earlier Python tool |
| --- | --- | --- |
| `verified-main-image.yml` | [`main-image`](csharp-main-image-producer.md) | `tools/verified_build.py` |
| `verified-release-image.yml` | [`release-image`](csharp-release-association.md) | `tools/verified_release.py` |
| `artifact-retention-probe.yml` | [`artifact-retention`](#retention-diagnosis) | `tools/artifact_retention.py` |

Inputs, outputs, permissions, events, artifact names and retention of both reusable workflows are
unchanged. A caller switches only when it pins a revision that contains this change. Callers with an
earlier pin keep the Python tools of that revision. A caller returns to Python by restoring its pin.

One commit always uses one pin for its build, reruns and release, because GitHub takes the caller
workflow from that commit. The two languages therefore never share a build run.

## Order before credentials

1. Resolve the repository and commit of the called workflow in the job identity. A short Bash check
   accepts only `andregoepel/workflows` and a full commit SHA.
2. Check out the producer at this commit, without stored credentials.
3. Install the SDK that `producer/global.json` names and build the producer in locked mode. It has no
   packages, and this step receives no token.
4. Log in to GHCR and run the command. Only these two steps name the `GITHUB_TOKEN`.

The Python tools used the interpreter of the runner image. The C# producer depends on
`actions/setup-dotnet` and on the exact SDK version that this action downloads from Microsoft.

## Input check

`AndreGoepel.Workflows.Producer check-inputs` validates the `INPUT_*` values and the calling
repository with the same code as the producer commands. It needs no token and sends no request. A
caller can run it in its own CI at the pinned revision to prove that its inputs are accepted.

## Retention diagnosis

```text
artifact-retention preflight SHA
artifact-retention observe RUN ATTEMPT SHA OUTPUT [--completed]
artifact-retention compare FIRST REPEATED
```

The commands follow the [diagnostic procedure](artifact-retention-probe.md) and send GET requests
only. An observation is written before a missing artifact is refused, and an existing file is never
replaced. Exit code 0 means success, and 1 means a refusal.

| Topic | C# behavior |
| --- | --- |
| Arguments | Positional instead of named. |
| Token | `GH_TOKEN` is required. Python used the login of the `gh` tool. |
| Observation file | The same schema and fields, with sorted keys and times in whole seconds. Files with fractional seconds, as Python wrote them, are refused in a comparison. |
| Artifact owner | Only the five known fields are recorded and compared. |

## Scenarios

These scenarios have 119 cases. The identity script runs only on Linux, where CI executes it.

| ID | Assertion | Tests | Cases |
| --- | --- | --- | ---: |
| w03-interface | Inputs, outputs, events, permissions and artifact settings of the reusable workflows stay compatible. | `WorkflowContractTests.Producer_CallerInterface_*`, `Producer_Job_*`, `MainImage_*`, `ReleaseImage_*` | 6 |
| w03-source-identity | Only this repository at a full commit is checked out, before any other source. | `WorkflowContractTests.Producer_Source_*`, `Producer_IdentityScript_*` | 10 |
| w03-command-binding | Each workflow starts its own command, passes every input once and exposes the token only to login and command. | `WorkflowContractTests.Producer_Command_*`, `Producer_Credentials_*` | 4 |
| w03-pinned-actions | Every external action in every workflow is pinned to a commit. | `WorkflowContractTests.Workflow_ExternalAction_*` | 11 |
| w03-no-python | The three entry points contain no Python. | `WorkflowContractTests.Workflow_ActiveEntryPoint_*` | 3 |
| w03-probe-workflow | The diagnosis starts only manually, uploads only in attempt 1 and always observes. | `WorkflowContractTests.Probe_*` | 1 |
| w03-input-check | Inputs are accepted or refused without a token, a request or a child process. | `ProducerCommandTests.Run_CheckInputs_*` | 2 |
| w03-retention-observation | Other policies, identities, active runs and changes during the observation refuse. | `RetentionProbeTests` | 28 |
| w03-retention-comparison | Only one unchanged artifact of the same run after exactly one rerun counts as retained. | `RetentionSnapshotTests` | 48 |
| w03-retention-command | A finding is recorded before the refusal, and nothing but GET requests is sent. | `ArtifactRetentionCommandTests` | 6 |

Two limits that had no test in either language are now exact: 512 characters for a build path
(`BuildConfigurationTests.Validated_PathLimit_IsExact`) and 64 KiB for a written document
(`CanonicalJsonTests`).

All cases of `test_artifact_retention.py` are covered by the three retention scenarios. The Python
tools and their tests stay in the repository until the website runs on the C# workflows.

## Limits

- No hosted run has used these entry points yet. A test repository must prove a build, a rerun, a
  release, its rerun and a refusal before the website changes its pin.
- The retention workflow can only be started on the default branch, so its hosted run follows the
  merge.
- `job.workflow_repository` and `job.workflow_sha` exist only on GitHub.com.
