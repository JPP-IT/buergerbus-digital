FROM node:24.24.0

WORKDIR /app

COPY package*.json ./
RUN node --version && npm ci

COPY . .

EXPOSE 5173

CMD ["npm", "run", "dev", "--", "--host"]
