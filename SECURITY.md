# Security Policy

## Reporting a vulnerability

Please do not open a public issue for a security vulnerability. Report it privately instead:

* by email: `agentsimpleidserver@gmail.com`
* on GitHub: [report a vulnerability](https://github.com/simpleidserver/SimpleIdServer/security/advisories/new)

Please include the affected package and version, the steps to reproduce the problem, and its impact. Tell us if you want to be credited.

## December 2026 security fixes

Five vulnerabilities are fixed in the first release published after 7.0.0. **Version 7.0.0 and earlier versions are affected: please upgrade**, then follow the steps in [After upgrading](#after-upgrading).

| # | Vulnerability | Severity | Affected versions | You are affected if |
|---|---|---|---|---|
| [1](#1-forged-signatures-with-a-json-web-key) | Forged signatures with a JSON Web Key | Critical | 4.0.3 to 7.0.0 | clients use DPoP or `private_key_jwt` |
| [2](#2-untrusted-clients-accepted-by-openid-federation) | Untrusted clients accepted by OpenID Federation | Critical | 5.0.1 to 7.0.0 | OpenID Federation is enabled and a trust anchor is configured |
| [3](#3-administration-api-open-to-any-reference-access-token) | Administration API open to any reference access token | High | 4.0.6 to 7.0.0 | at least one client uses reference access tokens |
| [4](#4-scim-realm-isolation-bypass) | SCIM realm isolation bypass | High | 5.0.0 to 7.0.0 | realms are enabled in SCIM |
| [5](#5-scim-passwords-stored-in-cleartext) | SCIM passwords stored in cleartext | Medium | all versions up to 7.0.0 | passwords are provisioned through SCIM |

### 1. Forged signatures with a JSON Web Key

**Packages:** SimpleIdServer.DPoP, SimpleIdServer.IdServer

A JSON Web Key can contain both a public key and a certificate. When the two did not match, the signature was verified with the certificate, but the key was identified by its public key.

**Impact:** knowing only someone's public key, an attacker could:

* use a stolen DPoP-bound refresh token without the private key;
* authenticate as a client that uses `private_key_jwt`, without its credentials.

**Fix:** signatures are verified with the public key, and the certificate is ignored. Keys provided by clients no longer share a signature cache.

**If you cannot upgrade yet:** there is no complete workaround.

### 2. Untrusted clients accepted by OpenID Federation

**Package:** SimpleIdServer.IdServer.Federation

The trust chain of a client was not validated during its registration, and the client chose its own scopes.

**Impact:** an attacker could register a client without the approval of a trust anchor, give it access to the administration API, and read the secrets of existing clients.

**Fix:** the whole trust chain is validated. A federated client only receives identity scopes and the API scopes listed in `OpenidFederationOptions.AllowedApiScopes`. Secrets are no longer returned.

**If you cannot upgrade yet:** remove the call to `AddOpenidFederation`.

### 3. Administration API open to any reference access token

**Package:** SimpleIdServer.IdServer

The administration API checked the issuer and the scope of JWT access tokens, but not those of reference (opaque) access tokens.

**Impact:** any valid reference token gave full access to the administration API, whatever its scope. Its holder could read and change clients and users, including the administrator's password.

**Fix:** reference tokens now pass the same checks as JWT tokens: issuer, signature, lifetime and scope.

**If you cannot upgrade yet:** configure all your clients to use JWT access tokens, and revoke the existing reference tokens.

### 4. SCIM realm isolation bypass

**Package:** SimpleIdServer.Scim

When the realm in the URL was blank, its owner was not checked and the results were not filtered by realm.

**Impact:** the owner of one realm could read, modify and delete the users and groups of all the other realms.

**Fix:** a blank realm is rejected, and a representation can no longer reference one that belongs to another realm.

**If you cannot upgrade yet:** use one SCIM instance per customer, or reject URLs whose first path segment is blank in your reverse proxy.

### 5. SCIM passwords stored in cleartext

**Package:** SimpleIdServer.Scim

Passwords provisioned through SCIM were stored in cleartext. Depending on the user schema, they were also returned by the API or could be guessed with search filters.

**Impact:** a client with read-only access could obtain the passwords of the users.

**Fix:** passwords are accepted but never stored, returned, logged or published. An attribute that cannot be returned can no longer be used to filter or sort.

**If you cannot upgrade yet:** stop sending passwords through SCIM.

## After upgrading

Upgrading stops the attacks, but does not undo what may already have happened.

### Remove the stored SCIM passwords (5)

Passwords saved by previous versions **remain in your database until you delete them**.

1. Delete them with the command for your database. Adapt the schema, table or collection name if you changed it.

   SQL Server:

   ```sql
   DELETE FROM [scim].[SCIMRepresentationAttributeLst] WHERE LOWER([FullPath]) = 'password';
   ```

   PostgreSQL:

   ```sql
   DELETE FROM scim."SCIMRepresentationAttributeLst" WHERE LOWER("FullPath") = 'password';
   ```

   MySQL and SQLite:

   ```sql
   DELETE FROM SCIMRepresentationAttributeLst WHERE LOWER(FullPath) = 'password';
   ```

   MongoDB:

   ```js
   db.representationAttributes.deleteMany({ FullPath: /^password$/i });
   ```

2. Ask the affected users to change their password wherever they use it.
3. Check your backups, the logs of SCIM bulk requests and your message bus: they can also contain passwords.

### Look for signs of an attack (1 to 4)

| # | What to check | What to do in case of doubt |
|---|---|---|
| 1 | Tokens issued to clients that use `private_key_jwt` or DPoP | Revoke their tokens |
| 2 | Clients registered through OpenID Federation | Delete the unknown ones, and renew the secrets of your other clients |
| 3 | Unknown clients, unknown users, and changes to administrator accounts | Delete them, then renew the client secrets and the administrator passwords |
| 4 | Unexpected changes to SCIM users and groups, and group members from another realm | Restore the data |

### Check the changes in behavior

* **Passwords in SCIM:** they are now ignored. If your users' passwords were provisioned through SCIM, you need another solution.
* **SCIM filters:** filtering or sorting by password returns a `400` error.
* **Administration API:** an access token with the right scope is now required to read the authentication methods, recurring jobs, registration workflows, statistics and templates, and to read or relaunch the error messages.
* **OpenID Federation:** the identifier of a federated client is now its entity identifier. API scopes other than `offline_access` must be added to `AllowedApiScopes`.
* **DPoP:** a proof whose key contains only a certificate is rejected.

## Credits

These vulnerabilities were reported by **Tibic4**. Thank you for the detailed reports and the responsible disclosure.
