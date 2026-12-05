# Dev and test only: a stand-in for BLUFOR Tracking. Never deployed.
FROM node:22-alpine
WORKDIR /app
COPY server.mjs tracking.html tracking.js ./
USER node
EXPOSE 7199
CMD ["node", "server.mjs"]
