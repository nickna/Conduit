# Private migration receipt

The protected release job holds the existing production lock while an authorized
operator runs the tested Admin migrator on a private host. The runner receives a
one-time signed statement from that operator. It has no Railway or PostgreSQL
credentials. This adds trust in the operator's identity, signing device and
inspection of the private results. A signature authenticates the statement.
It cannot prove what happened in the database independently.

## Before a release window

1. Protect both the tag and production environment, including who may edit its
   configuration variables. Restrict the operator key and GitHub status publisher
   to the authorized window. Use an independent reviewer to check the grant and
   target. Never set a repository or organization fallback for this grant.
2. Prepare the protected replacement with consumers stopped. Confirm backups,
   recovery, the approved source commit and the database identity as described in
   [migration deployment](migration-deployment-strategy.md). The private operator
   host must reach the approved primary from **inside** the migrator container.
   Validate the database hostname, private address, port, database name, role,
   cluster identifier, database OID, TLS verification and expected schema.
   If using a private tunnel, keep it loopback-only, preserve the certificate
   hostname, test the container path and revoke temporary access afterwards.
3. On a trusted operator host, generate an ephemeral Ed25519 key pair outside
   the checkout. Restrict the private file to the operator. For example, on a
   protected POSIX host with Node 22 or later, in a private directory, run

   ```sh
   umask 077
   openssl genpkey -algorithm Ed25519 -out operator.pem
   node -e "console.log(require('node:crypto').createPublicKey(require('node:fs').readFileSync('operator.pem')).export({type:'spki',format:'der'}).toString('base64url'))"
   ```

4. The reviewer sets the **production environment variable**
   `CONDUIT_MIGRATION_GRANT` to a single public JSON object. Give the same
   object to the operator as `grant.json`. Use the numeric GitHub user ID of
   the status publisher as a decimal string. Set expiry to Unix milliseconds
   with at least twenty minutes and at most six hours remaining when the
   production job creates the challenge. Archive the approved grant independently
   of the job artifacts for recovery. The target hash is SHA-256 in
   lowercase hex of a canonical private identity record with a fresh random
   32-byte salt and the approved connection and server identity from step 2.
   Retain the salt, canonical format and identity record privately. Exclude
   all passwords. The source pin is the exact reviewed release commit.

   ```json
   {
     "operatorId": "<decimal user ID>",
     "key": "<public SPKI in unpadded base64url>",
     "targetHash": "<64 hex characters>",
     "tag": "v1.2.3",
     "sha": "<40 hex characters>",
     "expires": 0
   }
   ```

## During the authorized release

1. Once registry preflight and GitHub status access checks pass, copy the JSON after `Public migration challenge`
   from the **current** production job log to `challenge.json`. Independently
   confirm run ID, attempt, nonce, repository, tag, commit and the three image
   digests in that run's validated `image-set.json`. Check the challenge's
   `previous` digests against the channel at preflight. For beta, also check
   `latestBefore` against the stable tags. The signature covers these rollback
   and comparison values. Confirm that the job is still waiting and the
   production lock and write fence are intact.
2. Independently verify the replacement identity again and compare its salted
   fingerprint to the reviewer pin. Before **any database write**, save the
   observed values as `preflight.json` and check them from the trusted checkout.

   ```json
   {
     "run": "<decimal run ID>", "attempt": "<decimal attempt>", "nonce": "<64 hex characters>",
     "before": "<observed target hash>",
     "admin": "ghcr.io/nickna/conduit-admin@sha256:<validated digest>",
     "preflight": true
   }
   ```

   ```sh
   node "$TRUSTED_CHECKOUT/scripts/ci/attest-migration.mjs" check challenge.json grant.json image-set.json preflight.json operator.pem
   ```

   Require exit zero and `PASS private migration preflight`. This checks the
   key, grant, release, observed target and at least 15 minutes left in the
   20-minute window. Stop if the remaining job time cannot cover migration,
   verification and status delivery. This check issues no receipt.
3. Run the exact
   `ghcr.io/nickna/conduit-admin@sha256:...` Admin digest once, with the tested
   private route, approved CA and verified TLS configuration. Use the isolated
   release login for `DATABASE_URL`, a 600-second migration lock timeout and
   Wolverine auto-provisioning off. Execute `dotnet /app/migrator/ConduitLLM.Migrator.dll`.
   Keep the actual exit code and complete stdout and stderr together in a
   restricted UTF-8 log. Preserve the original bytes, including line endings.
   The signer checks one ordered sequence from startup through lock acquisition,
   migration or an up-to-date schema, and final success. Never upload this log
   or export the connection to Actions.
4. Recheck identity using the same canonical format and salt. Check the complete
   ordered migration history on the primary, required guard definitions, seed
   results and messaging tables. Extend the preflight record in `evidence.json` only after
   witnessing the results. Use the exact log bytes for the SHA-256 digest. The
   helper checks these fields, the log and the release coordinates. It does
   not run a migration or establish the authenticity of local files.

   ```json
   {
     "run": "<decimal run ID>", "attempt": "<decimal attempt>", "nonce": "<64 hex characters>",
     "before": "<observed target hash>", "after": "<observed target hash>",
     "admin": "ghcr.io/nickna/conduit-admin@sha256:<validated digest>",
     "preflight": true, "exit": 0, "logHash": "<64 hex characters>",
     "seedVerified": true, "verifiedHistory": true, "guardsVerified": true
   }
   ```

5. Sign using the trusted, reviewed checkout. Inspect `status.json` before
   submitting it with the authorized GitHub account. The public payload is
   limited to a successful migration context, run identifiers, nonce and an
   opaque signature. Posting the status authorizes the waiting job to promote
   all three digests. The publisher needs commit status write access. The
   Actions job needs only read access for statuses.

   ```sh
   node "$TRUSTED_CHECKOUT/scripts/ci/attest-migration.mjs" challenge.json grant.json image-set.json evidence.json migration.log operator.pem >status.json
   ```

   Only after signing succeeds, confirm the job is still waiting, the SHA
   matches the reviewed grant and the operator approves promotion. Post once.

   ```sh
   gh api --method POST "repos/nickna/Conduit/statuses/$APPROVED_SHA" --input status.json --silent
   ```

6. The runner polls commit statuses every 15 seconds, paging back through
   the challenge window. Verification errors, duplicate matching statuses,
   lost access or timeout prevent promotion. Before writing registry tags it
   records the public receipt in the ledger and prints `Verified migration receipt`
   followed by the same JSON. Archive that record, job URL, attempt, status
   and ledger. Keep the grant and private evidence separately with the reviewer.
   Clear the grant, close temporary routes and retire the ephemeral signing key.
   A failed or expired job can leave migrated data behind. Keep the fence and
   follow [release recovery](../ci-validation.md#release-recovery). Never replay
   a prior receipt, repeat a migration blindly or force the success bit.
