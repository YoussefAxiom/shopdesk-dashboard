# Security policy

This repository is Youssef Ahmed's personal project. It is public so it can be read, not so it can be
changed: the code belongs to its author, and no modification is accepted without his explicit approval.

## Who can change this code

- `main` is protected: force pushes are rejected, the branch cannot be deleted, and every change has
  to arrive as a pull request.
- The only account with write access is the owner.
- Issues and pull requests from outside are welcome as reports. Opening one grants no permission to
  change the repository.

## Reporting a vulnerability

Use the repository's **Security** tab -> **Report a vulnerability** to open a private advisory, with the
affected page or file and the steps that reproduce the problem.

## Secrets

No credentials live in this repository. The demo accounts in `Data/Seed.cs` are documented local demo
credentials for a SQLite file created on first run; they are not used anywhere real.
