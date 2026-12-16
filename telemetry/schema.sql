CREATE TABLE IF NOT EXISTS installs (
  id TEXT PRIMARY KEY,
  name TEXT,
  platform TEXT NOT NULL,
  channel TEXT NOT NULL,
  version TEXT NOT NULL,
  os TEXT NOT NULL,
  first_seen TEXT NOT NULL,
  last_seen TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS counts (
  install_id TEXT NOT NULL,
  day TEXT NOT NULL,
  event TEXT NOT NULL,
  count INTEGER NOT NULL,
  PRIMARY KEY (install_id, day, event)
);

CREATE INDEX IF NOT EXISTS counts_day ON counts (day);
CREATE INDEX IF NOT EXISTS installs_last_seen ON installs (last_seen);
