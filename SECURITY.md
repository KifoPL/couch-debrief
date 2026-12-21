# Security

## Reporting a vulnerability

Please report security problems privately, not in a public issue:
open [Report a vulnerability](https://github.com/KifoPL/couch-debrief/security/advisories/new) on the repository's
Security tab. That creates a private advisory only the maintainer can see.

Say what you found, how to reproduce it, and which version of Couch Debrief you ran (Settings, Version). The fix ships
in a release, and the advisory is published once players have it.

## Supported versions

Only the latest release gets fixes. The app updates itself, so staying current is the fix.

## What's in scope

The app on your PC: how it stores your AI key and sign-ins (encrypted for your Windows account in
`%APPDATA%\CouchDebrief\settings.json`), the ChatGPT and GitHub sign-ins, the updater, and the bundled rrrocket parser.
Problems in an AI provider's own service belong with that provider.
