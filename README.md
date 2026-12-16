# XrmSync

[![Build Status](https://img.shields.io/github/actions/workflow/status/context-and-oss/XrmSync/ci.yml)](https://github.com/context-and-oss/XrmSync/actions)
[![NuGet](https://img.shields.io/nuget/v/XrmSync.svg)](https://www.nuget.org/packages/XrmSync)
[![GitHub release](https://img.shields.io/github/release/context-and-oss/XrmSync.svg)](https://github.com/context-and-oss/XrmSync/releases)
[![.NET](https://img.shields.io/badge/.NET-10.0-blue.svg)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

A dotnet tool for synchronizing Dataverse plugins, custom APIs, and webresources with your local code.

## Overview

XrmSync is a powerful tool that helps you manage and synchronize your Microsoft Dataverse plugins, custom APIs, and webresources. It analyzes your plugin assemblies and local webresource files, compares them with what's deployed in Dataverse, and performs the necessary create, update, or delete operations to keep them in sync.

## Features

- **Plugin Assembly Analysis**: Automatically analyzes .NET assemblies to discover plugin types, steps, and images
- **Intelligent Synchronization**: Compares local definitions with Dataverse and performs only necessary changes
- **Custom API Support**: Handles custom API definitions, request parameters, and response properties
- **Webresource Sync**: Synchronizes HTML, CSS, JavaScript, images, and other webresources from local folders
- **Managed Identity Management**: Link, update, or remove Azure AD managed identities for plugin assemblies — either inline as part of plugin sync or via the standalone `identity` command
- **Watch Mode**: Stay running and re-sync automatically whenever the plugin assembly is rebuilt or a webresource file changes
- **Dry Run Mode**: Preview changes without actually modifying your Dataverse environment
- **Solution-aware**: Deploys plugins and webresources to specific Dataverse solutions
- **Flexible Authentication**: URL-based Dataverse connections using browser, device-code, Azure CLI, or headless token-broker authentication
- **Configuration Files**: Support for JSON configuration files to streamline repetitive operations
- **Named Configurations**: Manage multiple environments (dev, staging, prod) in a single config file
- **Comprehensive Logging**: Configurable logging levels for debugging and monitoring

## Installation

### As a .NET Tool (globally)
```bash
dotnet tool install --global XrmSync
```

### As a .NET Tool (locally)
```bash
dotnet new tool-manifest # if you don't have a manifest file yet
dotnet tool install --local XrmSync
```

### From Source

1. Clone the repository:
```bash
git clone https://github.com/context-and-oss/XrmSync.git
cd XrmSync
```

2. Build and pack the project:
```bash
dotnet build
dotnet pack XrmSync/XrmSync.csproj
```

3. Install as a global tool:
```bash
dotnet tool install --global --add-source ./XrmSync/nupkg XrmSync
```

## Usage

### Plugin Synchronization

```bash
xrmsync plugins --assembly "path/to/your/plugin.dll" --solution-name "YourSolutionName"
```

### Webresource Synchronization

```bash
xrmsync webresources --folder "path/to/webresources" --solution-name "YourSolutionName"
```

#### Filtering by File Type

```bash
xrmsync webresources --folder "path/to/webresources" --solution-name "YourSolutionName" --file-extensions js css
```

### Watch Mode

Watch mode performs the normal sync and then keeps running, re-syncing automatically whenever its input changes: the plugin assembly being rewritten by a build triggers a plugin sync, and creating, changing, renaming or deleting any supported file anywhere under the webresource folder triggers a webresource sync. Press `Ctrl+C` to stop.

```bash
# Re-deploy the plugin assembly every time you rebuild it
xrmsync plugins --assembly "path/to/your/plugin.dll" --solution-name "YourSolutionName" --watch

# Re-upload webresources as you edit them
xrmsync webresources --folder "path/to/webresources" --solution-name "YourSolutionName" --watch
```

Watch can also be enabled per sync item in `appsettings.json`, which is the usual way to watch a plugin and a webresource folder at the same time:

```json
{
  "XrmSync": {
    "WatchDebounceMs": 500,
    "Profiles": [
      {
        "Name": "dev",
        "SolutionName": "MySolution",
        "AssemblyPath": "bin/Debug/net462/MyPlugin.dll",
        "Sync": [
          { "Type": "Plugin", "Watch": true },
          { "Type": "Webresource", "FolderPath": "src/webresources", "Watch": true }
        ]
      }
    ]
  }
}
```

```bash
# Runs both items once, then watches each of them independently
xrmsync --profile dev
```

Notes:

- Only `Plugin` and `Webresource` items are watchable. `PluginAnalysis` and `Identity` items run once in the initial pass and are then skipped (a warning is logged if they have `Watch: true`).
- `--watch` overrides the per-item `Watch` flags for the whole run; `--watch false` turns watching off even when items request it.
- Changes are debounced (`WatchDebounceMs`, default 500 ms, valid range 50–60000), so a build that rewrites the assembly several times results in a single sync. Syncs never overlap — a change arriving during a sync queues exactly one follow-up run.
- Only files the sync itself would read trigger a run: the watched assembly (not its `.pdb` or sibling assemblies), and webresource files with a supported extension that also matches `FileExtensions` when it is set.
- Webresources synced during a watch session are published automatically, so a saved file is live without a manual publish in the maker portal. This applies to the whole session including the initial pass, covers created and updated webresources (deleted records cannot be published), and is skipped when nothing changed. One-shot syncs never publish — publishing stays a deliberate step outside watch mode.
- A failing sync does not stop watching — the error is logged and the next change is picked up.
- Watch mode is ignored in CI mode (`--ci-mode`): a warning is logged and the tool exits after one pass, so a pipeline can never hang.
- The exit code of a watch session is the exit code of the initial sync pass.

### Configuration File Usage

For repeated operations or complex configurations, you can read the configuration from the appsettings.json file:
```bash
# Run all configured commands (plugins, webresources, analysis)
# If only one profile exists, or a profile named "default" exists, it's used automatically
xrmsync --profile myprofile

# Run a specific command with configuration
xrmsync plugins --profile myprofile
```

You can also override specific options when using a configuration file:
```bash
xrmsync plugins --dry-run --log-level Debug
```

#### Runtime CLI Overrides

When running via `--profile`, any sync-item field that isn't stored in the profile (e.g. environment-specific managed identity identifiers) can be supplied directly on the root command:

```bash
# Supply managed identity identifiers at runtime
xrmsync --profile pipepro --client-id <guid> --tenant-id <guid>

# Override the assembly path without editing appsettings.json
xrmsync --profile dev --assembly path/to/MyPlugin.dll

# Override folder and restrict file types
xrmsync --profile dev --folder path/to/webresources --file-extensions js css

# Combine profile with execution overrides and managed identity overrides
xrmsync --profile prod --dry-run --client-id <guid> --tenant-id <guid>
```

The root command accepts the following override options in addition to `--dry-run`, `--ci-mode`, and `--log-level`:

| Option | Applies to |
|--------|-----------|
| `--assembly` | Plugin sync, Plugin analysis, Identity |
| `--assembly-name` | Identity |
| `--solution` | All sync types |
| `--folder` | Webresource sync |
| `--file-extensions` | Webresource sync |
| `--prefix` | Plugin analysis |
| `--client-id` | Plugin sync, Identity (Ensure) |
| `--tenant-id` | Plugin sync, Identity (Ensure) |
| `--allow-empty-types` | Plugin sync |
| `--no-delete` | Plugin sync, Webresource sync |
| `--watch` | Plugin sync, Webresource sync |

### Command Line Options

#### Plugins Command

| Option | Short | Description | Required |
|--------|-------|-------------|----------|
| `--assembly` | `-a` | Path to the plugin assembly (*.dll) | Yes* |
| `--solution-name` | `-n` | Name of the target Dataverse solution | Yes* |
| `--client-id` | `--cid` | Azure AD application (client) ID for the managed identity to ensure on the assembly | No** |
| `--tenant-id` | `--tid` | Azure AD tenant ID for the managed identity to ensure on the assembly | No** |
| `--allow-empty-types` | `--allow-empty`, `--aet` | Keep plugin types registered when they no longer have steps instead of deleting them (avoids forcing a full upgrade of managed solutions) | No |
| `--no-delete` | `--additive`, `--nd` | Only create and update — never delete plugins, steps, images or custom APIs that no longer exist locally. Records that must be recreated because an immutable property changed are still replaced. | No |
| `--watch` | `--watch-mode` | Keep running and re-sync whenever the assembly changes. Overrides the per-item `Watch` setting. Ignored in CI mode. | No |
| `--dry-run` | | Perform a dry run without making changes | No |
| `--log-level` | `-l` | Set the minimum log level (Trace, Debug, Information, Warning, Error, Critical) | No |
| `--ci-mode` | `--ci` | Enable CI mode: prefix warnings/errors and reject browser/device-code authentication | No |
| `--profile` | `-p`, `--profile-name` | Name of the profile to load from appsettings.json | No |

*Required when not present in appsettings.json
**Optional; when either is supplied the managed identity is ensured as part of the sync, and both are required together. See [Managed Identity Management](#managed-identity-management).

#### Webresources Command

| Option | Short | Description | Required |
|--------|-------|-------------|----------|
| `--folder` | `-w`, `--path` | Path to the root folder containing the webresources to sync | Yes* |
| `--file-extensions` | `-e`, `--ext` | File extensions to include (e.g. js css). When omitted, all supported types are synced. | No |
| `--solution-name` | `-n` | Name of the target Dataverse solution | Yes* |
| `--no-delete` | `--additive`, `--nd` | Only create and update — never delete webresources that no longer exist in the local folder | No |
| `--watch` | `--watch-mode` | Keep running and re-sync whenever a webresource file changes. Overrides the per-item `Watch` setting. Ignored in CI mode. | No |
| `--dry-run` | | Perform a dry run without making changes | No |
| `--log-level` | `-l` | Set the minimum log level (Trace, Debug, Information, Warning, Error, Critical) | No |
| `--ci-mode` | `--ci` | Enable CI mode: prefix warnings/errors and reject browser/device-code authentication | No |
| `--profile` | `-p`, `--profile-name` | Name of the profile to load from appsettings.json | No |

*Required when not present in appsettings.json

**Supported Webresource Types:**
- HTML files (`.html`, `.htm`)
- CSS stylesheets (`.css`)
- JavaScript files (`.js`)
- XML data files (`.xml`)
- Image files (`.png`, `.jpg`, `.gif`, `.ico`, `.svg`)
- RESX string resources (`.resx`)
- XSL stylesheets (`.xsl`, `.xslt`)

The webresource name in Dataverse is determined by the file path relative to the specified folder root, prefixed with the solution name. For example:
- `wwwroot/js/script.js` → `[prefix]_[solution]/js/script.js`
- `wwwroot/css/styles.css` → `[prefix]_[solution]/css/styles.css`

#### Analyze Command

| Option | Short | Description | Required |
|--------|-------|-------------|----------|
| `--assembly` | `-a` | Path to the plugin assembly (*.dll) | Yes* |
| `--prefix` | `-pp` | Publisher prefix for unique names | No (Default: "new") |
| `--pretty-print` | `--pp` | Pretty print the JSON output | No |

*Required when not present in appsettings.json

#### Config Commands

**Config Validate Command**

| Option | Short | Description | Required |
|--------|-------|-------------|----------|
| `--profile` | `-p`, `--profile-name` | Name of the profile to validate | No (auto-selects if only one profile exists) |

**Config List Command**

| Option | Short | Description | Required |
|--------|-------|-------------|----------|
| No options | | Lists all profiles from appsettings.json | N/A |

### Managed Identity Management

A managed identity can be bound to a plugin assembly either **as part of plugin sync** or via the standalone **`identity`** command. The identity is created with the name `"{SolutionName} Managed Identity"` and linked through the assembly's managed identity lookup.

#### As part of plugin sync (recommended)

Supply `--client-id` and `--tenant-id` to the `plugins` command (or set `ManagedIdentityClientId`/`ManagedIdentityTenantId` on the Plugin sync item in `appsettings.json`). The managed identity is ensured right after the assembly is upserted — and runs regardless of whether the assembly binary changed, so an identity change applies even when the assembly itself is unchanged:

```bash
xrmsync plugins --assembly "path/to/your/plugin.dll" --solution-name "YourSolutionName" --client-id "<azure-app-client-id>" --tenant-id "<azure-tenant-id>"
```

#### Standalone command

Manage the identity for an assembly already deployed in Dataverse.

**Ensure** — creates and links a managed identity when none is linked, or **updates the existing one in place** when its application id, tenant id, or name has drifted:
```bash
xrmsync identity --operation Ensure --assembly "path/to/your/plugin.dll" --solution-name "YourSolutionName" --client-id "<azure-app-client-id>" --tenant-id "<azure-tenant-id>"
```

**Remove** — deletes the managed identity linked to the assembly (if any):
```bash
xrmsync identity --operation Remove --assembly "path/to/your/plugin.dll" --solution-name "YourSolutionName"
```

Managed identity handling only needs the *name* of the assembly as registered in Dataverse — the assembly is never analyzed. Use `--assembly-name` instead of `--assembly` when the local DLL isn't available (for example in a release pipeline that only deploys configuration):
```bash
xrmsync identity --operation Ensure --assembly-name "MyPlugin" --solution-name "YourSolutionName" --client-id "<azure-app-client-id>" --tenant-id "<azure-tenant-id>"
```

#### Identity Command Options

| Option | Short | Description | Required |
|--------|-------|-------------|----------|
| `--operation` | `-o`, `--op` | Operation to perform: `Ensure` or `Remove` | Yes |
| `--assembly` | `-a` | Path to the plugin assembly (*.dll) | Yes* |
| `--assembly-name` | `--plugin-name`, `--an` | Name of the plugin assembly as registered in Dataverse. Use instead of `--assembly` when the local DLL isn't available | Yes* |
| `--solution-name` | `-n` | Name of the target Dataverse solution | Yes* |
| `--client-id` | `--cid` | Azure AD application (client) ID for the managed identity | Yes (Ensure only) |
| `--tenant-id` | `--tid` | Azure AD tenant ID for the managed identity | Yes (Ensure only) |
| `--dry-run` | | Perform a dry run without making changes | No |
| `--log-level` | `-l` | Set the minimum log level (Trace, Debug, Information, Warning, Error, Critical) | No |
| `--ci-mode` | `--ci` | Enable CI mode: prefix warnings/errors and reject browser/device-code authentication | No |
| `--profile` | `-p`, `--profile-name` | Name of the profile to load from appsettings.json | No |

*Required when not present in appsettings.json. `--assembly` and `--assembly-name` are alternatives — supply one of them; `--assembly-name` wins when both are given.

> **Note**: The `--assembly`/`--assembly-name` option is used to locate the plugin assembly that is already registered in Dataverse. Only the assembly name is used, so `--assembly-name` avoids having to carry the DLL around just to derive it. `Ensure` is idempotent — if a managed identity is already linked and matches the supplied client/tenant, no change is made; if it has drifted, the existing record is updated in place (it is never deleted by `Ensure`). `Remove` does not fail when the assembly cannot be found — it logs a warning and exits successfully, so it's safe to run in teardown pipelines.

### Assembly Analysis

You can analyze an assembly without connecting to Dataverse:
```bash
xrmsync analyze --assembly "path/to/your/plugin.dll" --pretty-print
```

This outputs JSON information about the plugin types, steps, and images found in the assembly.

### Configuration Validation

You can validate your configuration files to ensure they are correctly set up:

```bash
# Validate the default (or only) profile
xrmsync config validate

# Validate a specific named profile
xrmsync config validate --profile dev

# Validate all profiles at once
xrmsync config validate --all

# Also verify that the authentication settings are eligible for CI
xrmsync config validate --all --ci-mode
```

The `config validate` command shows:
- Which configuration file is being used (appsettings.json, appsettings.Development.json, etc.)
- Resolved configuration values for each section (Plugin Sync, Plugin Analysis, Webresource Sync, Logger, Execution)
- Validation status with specific errors if any
- Dataverse connection settings (URL, credential selection, and required broker socket path)
- Available commands based on the configuration

Validation is offline: it does not sign in, request tokens, or check whether a broker socket is accessible. It returns exit code **0** on success and **1** on validation failure, including invalid connection settings or an unknown profile. Profiles containing Dataverse sync items require a URL; analysis-only profiles do not require connection settings. Explicitly configured connection settings are still checked, even when there are no profiles.

**Example output:**
```
Configuration: 'default' (from appsettings.json)

✓ Plugin Sync Configuration
  Assembly Path: C:\path\to\plugin.dll
  Solution Name: MySolution

✓ Webresource Sync Configuration
  Folder Path: C:\path\to\webresources
  Solution Name: MySolution

✓ Logger Configuration
  Log Level: Information
  CI Mode: false

✓ Execution Configuration
  Dry Run: false

Available Commands: plugins, webresources

Validation: PASSED
```

You can also list all available configurations:

```bash
# List all named configurations
xrmsync config list
```

**Example output:**
```
Available configurations (from appsettings.json):

  - default
    ✓ Configured: plugins, webresources

  - dev
    ✓ Configured: plugins

  - prod
    ✗ No valid configurations
```

### Dataverse Authentication

Authentication settings are **top-level keys**, outside the `XrmSync` section. They may be supplied in `appsettings.json`, `appsettings.{DOTNET_ENVIRONMENT}.json` (the environment defaults to `Production`), or environment variables. Environment variables override the same keys in JSON; environment-specific JSON overrides the base file.

| Key | Purpose |
| --- | --- |
| `DataverseUrl` | Required for commands that connect to Dataverse. Absolute HTTPS environment URL, without embedded credentials, a query, or a fragment. Legacy alias: `DATAVERSE_URL`. |
| `DataverseTenantId` | Optional authentication tenant ID or tenant domain for browser, device-code, and Azure CLI credentials. Omit or leave empty to retain the credential's default tenant behavior. Ignored by broker authentication. |
| `DataverseCredentialType` | `browser` (default), `devicecode`, `azcli`, or `broker`; values are case-insensitive and surrounding whitespace is ignored. Legacy alias: `DATAVERSE_CREDENTIAL_TYPE`. |
| `DataverseTokenBrokerSocket` | Required for `broker`: absolute path to a trusted Unix-domain token-broker socket supplied by the task runtime. |

If both a canonical key and its legacy alias are nonblank, the **canonical key wins**, even if the alias came from an environment variable. Prefer canonical keys consistently.

For an interactive workstation:

```json
{
  "DataverseUrl": "https://your-org.crm4.dynamics.com",
  "DataverseTenantId": "<authentication-tenant-id>",
  "DataverseCredentialType": "browser"
}
```

Browser/device-code credentials retain the library's persistent caching defaults, isolated by environment and, when supplied, tenant. Changing the tenant may require signing in again.

For a runtime-provided headless broker:

```json
{
  "DataverseUrl": "https://your-org.crm4.dynamics.com",
  "DataverseCredentialType": "broker",
  "DataverseTokenBrokerSocket": "/run/task-runtime/dataverse.sock"
}
```

The broker controls the identity and must grant access to the configured Dataverse environment. Broker failures are fail-closed: XrmSync does not fall back to a browser, device code, or Azure CLI. No app secret belongs in XrmSync's settings.

**CI mode hard-fails browser and device-code authentication**, including an omitted credential type (which defaults to browser). This applies to `--ci-mode`/`--ci` and configured `XrmSync:CiMode`, using the effective CLI override. Validation happens before client creation or token acquisition, and a root profile containing Dataverse sync items is rejected before any item runs. Use `azcli` with an already authenticated CLI session or `broker` with a runtime-provided socket. Dry runs still connect and are subject to this guard; local assembly analysis does not authenticate.

The plugin/identity commands' `--tenant-id` and `--client-id` identify the **managed identity linked to the plugin assembly**, not the credentials XrmSync uses to connect. Connection strings and `AZURE_CLIENT_ID`/`AZURE_CLIENT_SECRET`/`AZURE_TENANT_ID` alone are **not** authentication inputs for this CLI registration path.

### Configuration File Format

XrmSync supports JSON configuration files that contain all the necessary settings for synchronization and analysis. This is particularly useful for CI/CD pipelines or when you have consistent settings across multiple runs.

The configuration uses a profile-based structure under the XrmSync section, with global settings (DryRun, LogLevel, CiMode, WatchDebounceMs) and an array of named profiles. Each profile contains a list of sync items (Plugin, Webresource, PluginAnalysis) and, optionally, a profile-level solution name shared by those items. The profile-level `SolutionName` is only required when a solution-targeting item (Plugin, Webresource, Identity) needs it and doesn't set its own; profiles consisting solely of analysis items can omit it entirely.

A profile can also declare a shared `AssemblyPath` that is reused by every sync item that targets an assembly (Plugin, PluginAnalysis, Identity). Individual sync items may still set their own `AssemblyPath` and `SolutionName` to override the profile-level values. Resolution order is: CLI override → sync-item value → profile-level value.

#### JSON Schema

```json
{
  "XrmSync": {
    "DryRun": false,
    "LogLevel": "Information",
    "CiMode": false,
    "WatchDebounceMs": 500,
    "Profiles": [
      {
        "Name": "default",
        "SolutionName": "YourSolutionName",
        "AssemblyPath": "path/to/your/plugin.dll",
        "Sync": [
          {
            "Type": "Plugin",
            "Watch": false
          },
          {
            "Type": "Webresource",
            "FolderPath": "path/to/webresources",
            "FileExtensions": ["js", "css"],
            "Watch": false
          },
          {
            "Type": "PluginAnalysis",
            "PublisherPrefix": "contoso",
            "PrettyPrint": true
          }
        ]
      }
    ]
  }
}
```

#### Named Configurations

XrmSync supports multiple named configurations within a single appsettings.json file. This allows you to manage different environments (dev, staging, prod) or different projects in one configuration file.

**Using named configurations:**
```bash
# If only one profile exists, it's used automatically
xrmsync

# If multiple profiles exist, a profile named "default" is used automatically
xrmsync

# Otherwise, specify which profile to use
xrmsync --profile <profile-name>
```

**Example with multiple named configurations:**
```json
{
  "XrmSync": {
    "DryRun": false,
    "LogLevel": "Information",
    "CiMode": false,
    "Profiles": [
      {
        "Name": "default",
        "SolutionName": "DevSolution",
        "Sync": [
          {
            "Type": "Plugin",
            "AssemblyPath": "bin/Debug/net462/MyPlugin.dll"
          }
        ]
      },
      {
        "Name": "prod",
        "SolutionName": "ProdSolution",
        "Sync": [
          {
            "Type": "Plugin",
            "AssemblyPath": "bin/Release/net462/MyPlugin.dll"
          }
        ]
      }
    ]
  }
}
```

#### Executing All Configured Sub-Commands

When you call the root command with a configuration name, XrmSync will automatically execute all configured sub-commands for that configuration:

```bash
# This will run plugin sync, plugin analysis, and webresource sync
# for all that are configured in the 'default' configuration
xrmsync --profile default
```

XrmSync will only execute sub-commands that have their required properties configured. For example:
- Plugin sync runs only if `AssemblyPath` and `SolutionName` are provided
- Plugin analysis runs only if `AssemblyPath` is provided
- Webresource sync runs only if `FolderPath` and `SolutionName` are provided

#### Global Properties

| Property | Type | Description | Default |
|----------|------|-------------|---------|
| `DryRun` | boolean | Perform a dry run without making changes | false |
| `LogLevel` | string | Log level (Trace, Debug, Information, Warning, Error, Critical) | "Information" |
| `CiMode` | boolean | Enable CI mode for easier parsing in CI systems | false |
| `WatchDebounceMs` | number | Quiet period in milliseconds that [watch mode](#watch-mode) waits for after a file change before re-syncing (valid range 50–60000) | 500 |

#### Profile Properties

| Property | Type | Description | Default |
|----------|------|-------------|---------|
| `Name` | string | Name of the profile | Required |
| `SolutionName` | string | Name of the target Dataverse solution. Used by every sync item unless the item sets its own `SolutionName` | Required only when a solution-targeting item (Plugin, Webresource, Identity) needs it and doesn't override it; not needed for analysis-only profiles |
| `AssemblyPath` | string | Shared path to the plugin assembly (*.dll), reused by every assembly-based sync item that does not set its own `AssemblyPath` | null |
| `Sync` | array | List of sync items (see below) | Required |

#### Sync Item Properties

Each sync item must have a `Type` property indicating the sync type. In addition, any sync item that targets a solution (Plugin, Webresource, Identity) may set a `SolutionName` to override the profile-level value, and any assembly-based sync item (Plugin, PluginAnalysis, Identity) may set an `AssemblyPath` to override the profile-level shared value.

**Plugin Sync Item (Type: "Plugin")**

| Property | Type | Description | Default |
|----------|------|-------------|---------|
| `Type` | string | Must be "Plugin" | Required |
| `AssemblyPath` | string | Path to the plugin assembly (*.dll) | Profile-level `AssemblyPath` |
| `SolutionName` | string | Target Dataverse solution for this item | Profile-level `SolutionName` |
| `ManagedIdentityClientId` | string | Azure AD application (client) ID (GUID). When set, a managed identity is ensured on the assembly as part of the sync | null |
| `ManagedIdentityTenantId` | string | Azure AD tenant ID (GUID). Required together with `ManagedIdentityClientId` | null |
| `AllowEmptyTypes` | boolean | Keep plugin types registered when they no longer have steps instead of deleting them (avoids forcing a full upgrade of managed solutions) | false |
| `NoDelete` | boolean | Only create and update — never delete plugin types, steps, images or custom APIs that no longer exist locally. Records that must be recreated because an immutable property changed are still replaced. | false |
| `KeepTypes` | string[] | Full names of plugin types to register even though they declare no steps of their own (normally a type without steps is not synced). For types whose steps are created outside XrmSync, e.g. at runtime. Each name must be a concrete class implementing `IPlugin`. Combine with `NoDelete` so the externally created steps are not removed as orphans | null |
| `Watch` | boolean | Re-sync automatically whenever the assembly changes. See [Watch Mode](#watch-mode) | false |

**Webresource Sync Item (Type: "Webresource")**

| Property | Type | Description | Default |
|----------|------|-------------|---------|
| `Type` | string | Must be "Webresource" | Required |
| `FolderPath` | string | Path to the root folder containing webresources | Required |
| `SolutionName` | string | Target Dataverse solution for this item | Profile-level `SolutionName` |
| `FileExtensions` | string[] | File extensions to include (e.g. `["js", "css"]`). When omitted, all supported types are synced. | null |
| `NoDelete` | boolean | Only create and update — never delete webresources that no longer exist in the local folder | false |
| `Watch` | boolean | Re-sync automatically whenever a file under `FolderPath` changes. See [Watch Mode](#watch-mode) | false |

**Plugin Analysis Item (Type: "PluginAnalysis")**

| Property | Type | Description | Default |
|----------|------|-------------|---------|
| `Type` | string | Must be "PluginAnalysis" | Required |
| `AssemblyPath` | string | Path to the plugin assembly (*.dll) | Profile-level `AssemblyPath` |
| `PublisherPrefix` | string | Publisher prefix for unique names | "new" |
| `PrettyPrint` | boolean | Pretty print the JSON output | false |

**Identity Sync Item (Type: "Identity")**

| Property | Type | Description | Default |
|----------|------|-------------|---------|
| `Type` | string | Must be "Identity" | Required |
| `Operation` | string | Operation to perform: `Ensure` or `Remove` | Required |
| `AssemblyPath` | string | Path to the plugin assembly (*.dll) | Profile-level `AssemblyPath` |
| `AssemblyName` | string | Name of the plugin assembly as registered in Dataverse. Takes precedence over `AssemblyPath`, which then isn't needed at all | null |
| `SolutionName` | string | Target Dataverse solution for this item | Profile-level `SolutionName` |
| `ClientId` | string | Azure AD application (client) ID (GUID) | Required for Ensure |
| `TenantId` | string | Azure AD tenant ID (GUID) | Required for Ensure |

#### Example Configuration Files

**Basic sync configuration:**
```json
{
  "XrmSync": {
    "Profiles": [
      {
        "Name": "default",
        "SolutionName": "MyCustomSolution",
        "Sync": [
          {
            "Type": "Plugin",
            "AssemblyPath": "MyPlugin.dll"
          }
        ]
      }
    ]
  }
}
```

**Shared assembly path with a per-item solution override:**

`AssemblyPath` is declared once on the profile and reused by the plugin sync, analysis, and identity items. The webresource item targets a different solution than the rest of the profile by setting its own `SolutionName`:

```json
{
  "XrmSync": {
    "Profiles": [
      {
        "Name": "default",
        "SolutionName": "MyCustomSolution",
        "AssemblyPath": "bin/Release/net462/MyPlugin.dll",
        "Sync": [
          {
            "Type": "Plugin"
          },
          {
            "Type": "PluginAnalysis",
            "PublisherPrefix": "contoso",
            "PrettyPrint": true
          },
          {
            "Type": "Webresource",
            "FolderPath": "wwwroot",
            "SolutionName": "MyWebresourceSolution"
          }
        ]
      }
    ]
  }
}
```

**Full configuration with plugins, webresources, analysis, and managed identity:**

```json
{
  "XrmSync": {
    "DryRun": true,
    "LogLevel": "Debug",
    "CiMode": false,
    "Profiles": [
      {
        "Name": "default",
        "SolutionName": "MyCustomSolution",
        "Sync": [
          {
            "Type": "Plugin",
            "AssemblyPath": "bin/Release/net462/MyPlugin.dll"
          },
          {
            "Type": "Webresource",
            "FolderPath": "wwwroot",
            "FileExtensions": ["js", "css", "html"]
          },
          {
            "Type": "PluginAnalysis",
            "AssemblyPath": "bin/Release/net462/MyPlugin.dll",
            "PublisherPrefix": "contoso",
            "PrettyPrint": true
          },
          {
            "Type": "Identity",
            "Operation": "Ensure",
            "AssemblyPath": "bin/Release/net462/MyPlugin.dll",
            "ClientId": "d3b5e6a1-2c4f-4a8b-9e1d-7f3c6b8a2e4d",
            "TenantId": "a1b2c3d4-5e6f-7a8b-9c0d-1e2f3a4b5c6d"
          }
        ]
      }
    ]
  }
}
```

**Plugin sync with an inline managed identity:**

Instead of a separate `Identity` sync item, the managed identity can be ensured directly as part of the plugin sync. The identity identifiers can be kept out of source control and supplied at runtime via `--client-id`/`--tenant-id`.

```json
{
  "XrmSync": {
    "Profiles": [
      {
        "Name": "default",
        "SolutionName": "MyCustomSolution",
        "Sync": [
          {
            "Type": "Plugin",
            "AssemblyPath": "bin/Release/net462/MyPlugin.dll",
            "ManagedIdentityClientId": "d3b5e6a1-2c4f-4a8b-9e1d-7f3c6b8a2e4d",
            "ManagedIdentityTenantId": "a1b2c3d4-5e6f-7a8b-9c0d-1e2f3a4b5c6d"
          }
        ]
      }
    ]
  }
}
```

**Webresource-only configuration:**
```json
{
  "XrmSync": {
    "DryRun": false,
    "Profiles": [
      {
        "Name": "default",
        "SolutionName": "MyCustomSolution",
        "Sync": [
          {
            "Type": "Webresource",
            "FolderPath": "src/webresources"
          }
        ]
      }
    ]
  }
}
```

**Analysis-only configuration:**
```json
{
  "XrmSync": {
    "Profiles": [
      {
        "Name": "default",
        "SolutionName": "MySolution",
        "Sync": [
          {
            "Type": "PluginAnalysis",
            "AssemblyPath": "../../../bin/Debug/net462/ILMerged.SamplePlugins.dll",
            "PublisherPrefix": "contoso",
            "PrettyPrint": false
          }
        ]
      }
    ]
  }
}
```

### Examples

#### Plugin synchronization:
```bash
xrmsync plugins --assembly "MyPlugin.dll" --solution-name "MyCustomSolution"
```

#### Webresource synchronization:
```bash
xrmsync webresources --folder "wwwroot" --solution-name "MyCustomSolution"
```

#### Webresource sync filtered by file type:
```bash
xrmsync webresources --folder "wwwroot" --solution-name "MyCustomSolution" --file-extensions js css
```

#### Dry run for webresources:
```bash
xrmsync webresources --folder "wwwroot" --solution-name "MyCustomSolution" --dry-run
```

#### Using a configuration file to run all configured commands:
```bash
# Runs all configured sub-commands (plugin sync, analysis, webresource sync)
# from the specified profile
xrmsync --profile myprofile

# If only one profile exists, or a profile named "default" exists, it's used automatically
xrmsync
```

#### Using a specific named configuration:
```bash
xrmsync --profile prod
```

#### Running a specific sub-command with configuration:
```bash
# Uses the configuration but only runs the plugins command
xrmsync plugins --profile dev
```

#### Configuration file with CLI overrides:
```bash
xrmsync plugins --dry-run --log-level Debug
```

#### Dry run with debug logging:
```bash
xrmsync plugins --assembly "MyPlugin.dll" --solution-name "MyCustomSolution" --dry-run --log-level Debug
```

## Configuration

### Dataverse Connection

XrmSync utilizes the Dataverse Connection NuGet package to manage connections to your Dataverse environment.
See the [Dataverse Connection documentation](https://github.com/context-and-oss/DataverseConnection) for more details on how to configure connections.

### Option Priority

When using configuration files with CLI options, the following priority order applies:

1. **CLI arguments** (highest priority) - Override everything
2. **Configuration file values** - Used when CLI arguments are not provided
3. **Default values** (lowest priority) - Used when neither CLI nor config file specify a value

### Logging

Configure logging levels using the `--log-level` option:

- `Trace`: Most detailed logging
- `Debug`: Detailed information for debugging
- `Information`: General information (default)
- `Warning`: Warning messages only
- `Error`: Error messages only
- `Critical`: Critical errors only

## Azure DevOps Pipeline support

Use an `AzureCLI@2` task to provide an authenticated Azure CLI session, then explicitly select `azcli`. The Azure service connection's identity must also be configured as a Dataverse application user with the required permissions. A Power Platform service connection's client-secret variables alone do not authenticate XrmSync.

After building your plugin and restoring the local tool manifest, a validation step can use:

```yaml
parameters:
  - name: azureServiceConnection
    type: string
  - name: dataverseUrl
    type: string
  - name: solutionName
    type: string

steps:
- task: AzureCLI@2
  displayName: 'Validate Dataverse plugins'
  inputs:
    azureSubscription: ${{ parameters.azureServiceConnection }}
    scriptType: pscore
    scriptLocation: inlineScript
    workingDirectory: '$(BasePath)/Tools'
    inlineScript: |
      dotnet tool run xrmsync plugins --assembly "$(PluginAssemblyPath)" --solution "${{ parameters.solutionName }}" --dry-run --ci-mode
      exit $LASTEXITCODE
  env:
    DataverseUrl: ${{ parameters.dataverseUrl }}
    DataverseCredentialType: azcli
```

Alternatively, use the broker settings above when your agent runtime supplies a trusted Dataverse token broker. XrmSync does not create the broker or establish an Azure CLI login for you.

## Project Structure

The solution consists of several projects:

- **XrmSync**: Main command-line application
- **SyncService**: Core synchronization logic and services
- **Dataverse**: Dataverse connection and data access layer
- **AssemblyAnalyzer**: Assembly analysis and reflection utilities
- **Model**: Shared data models and entities

## How It Works

### Plugin Synchronization

1. **Assembly Analysis**: The tool analyzes your plugin assembly to discover:
   - Plugin types and their attributes
   - Plugin steps (event handlers)
   - Plugin images (entity snapshots)
   - Custom API definitions

2. **Dataverse Comparison**: It connects to your Dataverse environment and compares:
   - Existing plugin assemblies and their metadata
   - Current plugin registrations
   - Custom API configurations

3. **Synchronization**: Based on the comparison, it performs:
   - Creates new plugin types and steps
   - Updates existing configurations
   - Removes obsolete registrations
   - Manages custom API definitions

### Webresource Synchronization

1. **Local File Discovery**: The tool scans your local folder to discover:
   - All files matching supported webresource types
   - File paths relative to the specified root folder
   - File content and MIME types

2. **Dataverse Comparison**: It connects to your Dataverse environment and compares:
   - Existing webresources in the solution
   - Content hashes to detect changes
   - Webresource names and types

3. **Synchronization**: Based on the comparison, it performs:
   - Creates new webresources
   - Updates modified webresources with new content
   - Removes webresources that no longer exist locally
   - Associates webresources with the specified solution

## Development

### Prerequisites

- .NET 10 SDK
- Visual Studio 2022 or VS Code
- Access to a Dataverse environment for testing

### Building
```bash
dotnet build
```

### Testing
```bash
dotnet test
./scripts/Test-Samples.ps1 -SkipBuild
```

### Contributing

1. Fork the repository
2. Create a feature branch
3. Make your changes
4. Add tests if applicable
5. Submit a pull request

## License

This project is licensed under the MIT License. See the [LICENSE](LICENSE) file for details.

## Support

For issues, questions, or contributions, please visit the [GitHub repository](https://github.com/context-and-oss/XrmSync).

---

**Copyright (c) 2025-2026 Context& A/S**
