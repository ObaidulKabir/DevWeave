# Deploying DevWeave

Every merge to `main` deploys to production. `.github/workflows/ci.yml` does it in this order, and stops at the first
failure:

1. **Tests and builds**, on GitHub's machines: the backend with its tests, and Studio.
2. **Images**, on GitHub's machines: `api`, `workers` and `studio` are built, tagged with the DevWeave version
   (`docs/version-policy.md`) and stored in GitHub's container registry as `ghcr.io/obaidulkabir/devweave:<service>-<version>`.
3. **Deploy**, on the production server: `scripts/ops/deploy-version.sh <version>` downloads all three images, starts
   them, and waits until the API reports ready. The API applies its database migrations as it starts.

Nothing is compiled on the production server. On 2026-12-06 the server did build the images itself: the site stopped
answering for at least 13 minutes while the API compiled, and the deploy took 40 minutes instead of 10.

A pull request runs steps 1 and 2 without storing the images, so a broken Dockerfile is found before it is merged.

## If a deploy fails

| It failed while | The site | Do this |
| --- | --- | --- |
| Testing or building | Keeps running the previous version | Fix it and merge the fix |
| Storing images | Keeps running the previous version | Run the job again from the Actions page. Each upload is already tried five times |
| Downloading images | Keeps running the previous version | Run the job again from the Actions page |
| Waiting for the API to be ready | May be down | Read the API's log at the end of the job. Go back to the previous version, below |

## Going back to an earlier version

On the server, in the repository's folder:

```bash
docker login ghcr.io -u <GitHub user>      # a personal access token with read:packages as the password
bash scripts/ops/deploy-version.sh 1.4.87
docker logout ghcr.io
```

Versions before this way of deploying have no stored images, so the earliest you can go back to is the first version
deployed with it. Going back does not undo database migrations. They only add to the database unless a pull request says
otherwise, so an earlier version runs on a newer database.

## After changing `.env` on the server

```bash
docker compose -f docker-compose.yml --profile app up -d --no-build
```

`--no-build` matters: it starts the version that is already there instead of compiling on the server.
