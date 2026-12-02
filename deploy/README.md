# Run the SaffronWok API on EC2

The package targets an Ubuntu EC2 host with the .NET 10 ASP.NET Core runtime,
PostgreSQL and Nginx. Kestrel listens on `127.0.0.1:5081`. Use a separate
database and systemd unit if this host also runs SaffPOS.

## Package and copy

For a GitHub-built package, open **Actions → Package EC2 API**, select a
successful run for the desired commit, and download the
`saffronwok-api-ec2` artifact. Unzip the artifact to obtain the deployment
archive and its SHA-256 checksum. Verify the archive before uploading it and
verify the same hash on EC2 before extracting it.

To build locally, use the .NET SDK pinned by the repo.

```bash
bash deploy/package-api.sh /tmp/saffronwok-api.tar.gz
```

Copy the archive using your authorized EC2 access. Install the .NET 10 ASP.NET
Core runtime at `/usr/bin/dotnet`, PostgreSQL and Nginx on the host. Put
PostgreSQL data and backups on encrypted storage. Keep PostgreSQL and port 5081
private. Expose HTTPS through the security group and restrict SSH to your
administration path.

## Initialize PostgreSQL and install the service

As a host administrator, create the service user, unpack the versioned package,
and create a database role with a generated password. The password is prompted
by `createuser`.

```bash
sudo useradd --system --no-create-home --shell /usr/sbin/nologin saffronwok-api
release="/opt/saffronwok-api/releases/$(date -u +%Y%m%d%H%M%S)"
sudo install -d -m 0755 "$release"
sudo tar --no-same-owner -xzf /tmp/saffronwok-api.tar.gz -C "$release"

sudo -u postgres createuser --pwprompt saffronwok
sudo -u postgres createdb --owner=saffronwok saffronwok
psql -h 127.0.0.1 -U saffronwok -d saffronwok -W \
  --set=ON_ERROR_STOP=1 --single-transaction --file="$release/deploy/schema.sql"
```

On upgrades, reuse the existing service user and database. Back up the database,
unpack to a new release directory, and run the packaged schema before restarting
the service. The schema uses idempotent table and index creation for the current release.

```bash
sudo install -d -m 0700 /etc/saffronwok-api
sudo install -m 0600 "$release/deploy/saffronwok-api.env.example" /etc/saffronwok-api/api.env
sudoedit /etc/saffronwok-api/api.env
```

Set the database password in the connection string. Generate signing and SMS
worker keys independently with `openssl rand -base64 32`, using your approved
secret storage. Share only the worker key with the SIM worker. Keep the signing
key stable across deploys so pending codes and encrypted SMS remain usable.
Preserve the populated environment file on subsequent deploys.

```bash
sudo ln -sfn "$release" /opt/saffronwok-api/current
sudo install -m 0644 "$release/deploy/saffronwok-api.service" /etc/systemd/system/saffronwok-api.service
sudo systemctl daemon-reload
sudo systemctl enable saffronwok-api
sudo systemctl restart saffronwok-api
curl -fsS http://127.0.0.1:5081/health
curl -fsS http://127.0.0.1:5081/health/ready
```

If either probe fails, check `sudo journalctl -u saffronwok-api -n 50 --no-pager`.
The readiness endpoint checks database connectivity and required tables.

## Configure HTTPS

Point the deployment DNS name at the host. Obtain a TLS certificate for that
name through your usual Nginx/ACME process. If using Certbot on a host already
running Nginx, set up an HTTP virtual host for the new name and use the Nginx or
webroot challenge to avoid stopping existing sites.

Set the hostname and certificate paths in the packaged `nginx.conf`, then enable
it as a separate Nginx site. Validate with `sudo nginx -t` before reloading Nginx.
Run `curl -fsS https://YOUR_HOSTNAME/health` from outside the host to verify TLS
and proxy routing. This configuration passes a single client address from the
local Nginx hop to the API's rate limiter.

Production enables customer accounts and phone verification once the database
is configured. Verification request delivery also needs the SIM worker token
and a worker polling the queue over HTTPS. The local test code is disabled in
Production. The bundled development catalog is available only in Development.

## Connect the SaffPOS catalog

Set `SaffPos__BaseUrl=https://pos.saffronwok.com` and `SaffPos__CatalogToken` together in the server
environment file. Use the HTTPS origin and the same catalog-scoped token as `MobileCatalog__Token` on SaffPOS. A
configured API reads the POS catalog in Production and Development. Without
these settings, the bundled sample catalog is available only in Development.

The adapter uses these SaffPOS routes:

- `GET /api/mobile/catalog?eventId={optional}` returns `selectedEventId`,
  `events`, `featured`, and `menu`. When no stop is live and none is
  requested, return the upcoming events and null for both the selected event
  and menu. An explicit request for a published stop returns that stop's menu.
- `GET /api/mobile/events/{eventId}/menu` returns `eventId`, `currency`,
  optional `venueNote`, and `items`. Each item includes `dishId`, `name`,
  `priceCents`, and the effective `soldOut` flag. Category, description, and
  HTTPS photo URL are optional. Unknown events return 404.

For the catalog event display fields, the adapter expects `eventId`, `truckId`,
`truckName`, `name` (event name), `address`, `status` (`live` for serving now),
`latitude`, and `longitude`. The shipped contract also sends `venueName`,
`venueNote`, `badgeColor`, `displayHours`, `startsAt`, `endsAt`, and `timeZone`.
The API maps `featured` to the existing mobile `specials` response in feed order.
Each entry provides `eventId`, `dishId`, `name`, `label`, `tagline`,
`displayOrder`, and the resolved `homePhotoUrl`. Upcoming specials can
appear without a default menu. The app loads a stop's menu when the customer
opens it and highlights the featured dish by ID. Prices appear on the Home
card when the feed supplies `priceCents`.

The app fetches `homePhotoUrl` and menu `photoUrl` directly over HTTPS without
the catalog token and caches photos by their full URL.

### Future order tracking

SaffPOS `New` maps to **Received**, `Preparing` to **Preparing**, `Completed`
to **Ready for Pickup**, and `Cancelled` to **Cancelled**. Kitchen completion
does not record handoff. The future customer active-order feed must include
ready orders, even though the staff kitchen queue excludes them.
