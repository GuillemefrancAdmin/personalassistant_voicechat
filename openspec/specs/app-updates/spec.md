# app-updates Specification

## Purpose

Enables the publisher to distribute safe installers through private GitHub releases and lets configured clients receive updates without losing their local settings.

## Requirements

### Requirement: Release artifacts exclude local secrets
Release installers SHALL NOT contain the publisher's `.env`, private tokens, API keys, or other local secrets. Their initial configuration SHALL come only from a reviewed credential-free template. Publication SHALL NOT offer a mode that embeds the publisher's local configuration.

#### Scenario: Local environment contains credentials
- **WHEN** the publisher builds a release on a machine whose `.env` contains a GitHub token and API keys
- **THEN** neither the `.env` nor those values occur in the installer or other uploaded assets

#### Scenario: Legacy key-stripping option
- **WHEN** a release is requested with an old key-stripping or server-configuration option
- **THEN** it cannot cause local `.env` values or secrets to be included

### Requirement: Existing client configuration is preserved
Installing, updating or reinstalling SHALL leave an existing app `.env` and user settings intact. A fresh install without `.env` SHALL receive a credential-free starter configuration.

#### Scenario: Update an existing client
- **WHEN** an existing client installs a new version with a configured `.env`
- **THEN** the file remains unchanged and its settings and GitHub update token remain usable after restart

#### Scenario: Fresh installation
- **WHEN** the installer runs where there is no app `.env`
- **THEN** it installs a credential-free starter configuration for the user to configure locally

### Requirement: Private updates use client-local access
Each client SHALL use its own locally configured read-only token for the private repository; the installer SHALL NOT distribute that token. A client without a valid token SHALL report why it cannot check updates and SHALL NOT claim to be up to date.

#### Scenario: Client without a token
- **WHEN** a client has no configured GitHub update token
- **THEN** it reports that update checks are not configured and does not download an update

#### Scenario: Client with a token
- **WHEN** automatic checks are enabled and a configured client finds a newer published release
- **THEN** it downloads and verifies the installer and offers it for the user's approval

### Requirement: Release and client setup guidance
The release documentation SHALL explain version bumping, commit and push, the release command, client-specific token setup, client configuration preservation, and recovery when an old installer replaced settings. It SHALL state that update installation requires user approval.

#### Scenario: First remote setup
- **WHEN** an operator follows the documented first-install steps
- **THEN** they can configure server settings and a repository-scoped read-only token locally without placing either in the release
