FROM node:22-alpine AS base
WORKDIR /app
ENV PNPM_HOME="/pnpm"
ENV PATH="$PNPM_HOME:$PATH"
RUN corepack enable
COPY package.json pnpm-lock.yaml .npmrc ./

FROM base AS prod-deps
RUN --mount=type=cache,id=pnpm,target=/pnpm/store pnpm install --prod --frozen-lockfile

FROM base AS builder
RUN --mount=type=cache,id=pnpm,target=/pnpm/store pnpm install --frozen-lockfile
COPY . .

# Node's default heap (~2 GB) is too small for the production Vite build.
ENV NODE_OPTIONS=--max-old-space-size=4096
RUN pnpm run build

FROM node:22-alpine
WORKDIR /app
COPY --from=prod-deps /app/node_modules node_modules/
COPY --from=builder /app/build build/
COPY package.json .
EXPOSE 3000
ENV NODE_ENV=production
ENV PORT=3000
# adapter-node rejects request bodies above 512K by default. Allow uploads proxied
# to the API (50 MB past paper PDFs); the API enforces per-endpoint limits.
ENV BODY_SIZE_LIMIT=52M
USER node
CMD [ "node", "build" ]
