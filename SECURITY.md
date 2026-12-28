# Security

Please report problems privately through [GitHub's advisory form](https://github.com/the-decrypter/Penchant/security/advisories/new) rather than in an issue.

What Penchant does that is worth scrutiny:

- It sends mouse and keyboard input, using `SendInput`. It does not record the keyboard; the shortcut box only listens while you press *Record*.
- It updates itself. Only installers attached to this repository's releases are used, over HTTPS, and only if they match the SHA-256 GitHub publishes for the file. Whoever controls this GitHub account controls updates.
- It runs without administrator rights, and never asks for them.
