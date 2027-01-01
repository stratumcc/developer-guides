import express from 'express';
import session from 'express-session';
import { RedisStore } from 'connect-redis';
import { client } from './client.js';

const app = express();
app.use(
  session({
    store: new RedisStore({ client, prefix: 'myapp:sess:' }),
    secret: process.env.SESSION_SECRET,
    resave: false,
    saveUninitialized: false,
    cookie: { secure: true, httpOnly: true, sameSite: 'lax' },
  }),
);

app.get('/', (req, res) => {
  req.session.views = (req.session.views ?? 0) + 1;
  res.json({ views: req.session.views });
});

app.listen(8080);
