# Security policy

> This repository is an independent fork of PhoneBox (see [docs/FORK.md](docs/FORK.md)). Report a vulnerability in a
> change made by this fork through [this repository's private vulnerability reporting](https://github.com/DanielVMedeiros/phone-box-proprio/security/advisories/new).
> Vulnerabilities in the original code go to the original project, as described below.

Please report vulnerabilities through [GitHub private vulnerability reporting](https://github.com/ersinkoc/phonebox/security/advisories/new).
Include the affected version, operating system, connection mode (USB or paired Wi-Fi), reproduction steps and impact.
Do not include access tokens, pairing keys, calendar URLs or personal session transcripts.

Security fixes target the latest release. Install the latest agent and Android app together when a fix changes both sides.

PhoneBox can run shortcuts and control local applications. Keep the agent on loopback, its key-checked USB tunnel or its
authenticated, pinned-TLS Wi-Fi connection. Custom HTML widgets are sandboxed; they must use the documented widget messaging interface.
