# UniShare React frontend

The React/Vite app is a gradual frontend layer inside the existing ASP.NET MVC 5 (.NET Framework 4.8) application. Razor continues to own routes, sessions, authorization, antiforgery tokens, and business operations. React currently powers the shared account menu and profile panel; its profile data comes from the existing authenticated `Account/Profile` MVC action through Axios.

## Requirements

- Node.js 20.19+ or 22.12+ (the current project environment uses Node 26).
- npm 10+.
- Visual Studio 2022 with the ASP.NET and web development workload for the MVC 5/IIS Express backend.

## Development

1. From the UniShare project root, run `npm ci` once.
2. Start UniShare with the Visual Studio IIS Express profile on `https://localhost:44356`.
3. In another terminal opened at the UniShare project root, run `npm run dev` (Vite listens at `http://localhost:5173`).
4. Sign in through the MVC app. In Debug builds the Razor layout loads Vite's HMR client and React entry point; Vite proxies `/Account` requests to IIS Express when opening the frontend host directly.

The IIS Express HTTPS port and Vite proxy target are configured in `vite.config.js` and should be changed together if the project port changes. The browser may request permission to trust/use the local IIS Express certificate on first run.

## Production build and deployment

Run `npm ci` and `npm run build` from the UniShare project root before building or publishing the MVC project. The root npm scripts point to `frontend/vite.config.js`. Vite writes fingerprinted assets and `.vite/manifest.json` into `Scripts/react-app`. The MVC project includes files in that directory for IIS publishing. Release builds read the manifest and emit app-relative asset URLs; they do not require Node.js or a running Vite server.

Deploy the generated `Scripts/react-app` directory with the MVC site. Do not deploy `frontend/node_modules`. IIS serves the generated JavaScript and CSS as static files. Fingerprinted files under `Scripts/react-app/assets` receive a one-year cache lifetime; each build changes the filename when the content changes.

## Structure

- `src/components`: React UI islands mounted by Razor.
- `src/hooks`: reusable React state/data hooks.
- `src/services/apiClient.js`: shared Axios session and error configuration.
- `package.json` and `package-lock.json`: root-level npm scripts and pinned dependencies.
- `vite.config.js`: dev server, MVC proxy, and production output configuration.
- `Scripts/react-app`: generated production output (ignored by Git; recreate with `npm run build`).

State-changing actions continue to use MVC forms with server-generated antiforgery tokens. Add a token-aware Axios method before introducing React POST/PUT/DELETE requests.
