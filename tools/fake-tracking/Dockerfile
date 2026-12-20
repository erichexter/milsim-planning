# Dev and test only: a stand-in for BLUFOR Tracking. Never deployed.
FROM node:22-alpine
WORKDIR /app
# The build context is the REPO ROOT, so the one fixture (#985) is reachable. The fake Tracking,
# the API seed and the Playwright specs all read the same accounts from it; before that the two
# identities were written out in five places and nothing checked they agreed.
COPY tools/fake-tracking/server.mjs tools/fake-tracking/game.mjs tools/fake-tracking/tracking.html tools/fake-tracking/tracking.js ./
COPY fixtures/raven.json ./fixtures/raven.json
USER node
EXPOSE 7199
CMD ["node", "server.mjs"]
