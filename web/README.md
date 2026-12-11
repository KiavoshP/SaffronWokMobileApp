# SaffronWok web app

The React app uses the same public catalog as the mobile app. It reads
`GET /api/bootstrap` and `GET /api/events/{eventId}/menu`. Images are loaded
from their public HTTPS URLs. User and Rewards display launch notices.

## Run locally

From this folder, use Node.js 22.12 or later.

```sh
npm ci
npm run dev
```

Vite proxies catalog requests to `https://api.saffronwok.com`.
Set `SAFFRONWOK_API_TARGET` in the environment to use another backend.
For production, the bundle uses same-origin API requests by default.
`VITE_API_ORIGIN` can override this at build time if that API origin allows
the website origin through CORS.

## Build and host at app.saffronwok.com

Run `npm run build` and copy the contents of `dist/` to the static site root.
The sample `deploy/nginx.conf` is for hosting on the current mobile API EC2
instance, where the API listens on loopback port 5081. It expects the static
build in `/var/www/saffronwok-app`. Use it as a separate virtual host after
pointing the new DNS record at the host and issuing the app hostname's TLS
certificate. The two catalog routes proxy to the existing API without changing
its public hostname or requiring browser CORS configuration.

Validate the Nginx configuration before reloading. After deployment, verify
`/api/bootstrap` over HTTPS and open an upcoming event's menu from Home and
Locator. Test photo fallback, location switching, and directions on a phone.
