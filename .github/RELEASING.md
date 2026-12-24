# Publishing HornetCloakColor

## One-time setup

Create a service account for the Michael4d45 team on Thunderstore. Add its token to [GitHub Actions secrets](https://github.com/Michael4d45/HornetCloakColor/settings/secrets/actions) as a repository secret named `THUNDERSTORE_TOKEN`. Keep the token out of commits and release notes.

## Release checklist

1. Set the three-part version in `Directory.Build.props`. Build locally and commit the updated `manifest.json` too. If the shader changed, [regenerate all three platform bundles](../Shaders/README.md) and commit them with the shader.
2. Run the [installed-game checks](../HornetCloakColor.Tests/README.md). GitHub runners skip the six checks requiring a local game installation. To test packaging without publishing, open [Thunderstore release](https://github.com/Michael4d45/HornetCloakColor/actions/workflows/thunderstore.yml) and select **Run workflow** on the intended branch.
3. [Create a GitHub release](https://github.com/Michael4d45/HornetCloakColor/releases/new) pointing to the tested commit. Use a matching tag such as `v2.1.0` or `2.1.0`. Publish it as a stable release. Leave the ZIP upload to the workflow.

The workflow tests and builds the tagged source, attaches the versioned ZIP to GitHub, then verifies its SHA-256 before publishing that exact asset to the Hollow Knight Silksong community. The community and categories come from [thunderstore.toml](../thunderstore/thunderstore.toml). Pushing a tag alone, saving a draft, publishing a prerelease, editing release notes or manually running the workflow does not publish to Thunderstore.

If the token is missing, the GitHub ZIP remains available. Add the secret, then choose **Re-run failed jobs** on the release run to retry only the publish job. Re-running all jobs will hit the existing asset. If an upload timed out, check Thunderstore for the version before retrying.

The build downloads SSMP as a compile-time reference only. When updating SSMP, update both its version and the ZIP checksum in [package.sh](package.sh).
