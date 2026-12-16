CREATE TABLE analysis_session (
 session_id INTEGER PRIMARY KEY, started_utc TEXT NOT NULL, period_from_utc TEXT, period_to_utc TEXT,
 status TEXT NOT NULL CHECK(status IN ('OPEN','DONE')), CHECK(period_from_utc < period_to_utc));
CREATE TABLE data_source (
 source_id INTEGER PRIMARY KEY, session_id INTEGER NOT NULL REFERENCES analysis_session,
 kind TEXT NOT NULL CHECK(kind IN ('EVTX','LOCAL','DRAFT','JSON')), locator TEXT NOT NULL,
 skipped_count INTEGER NOT NULL CHECK(skipped_count>=0), read_errors_json TEXT);
CREATE TABLE category (category_id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE);
CREATE TABLE rule (
 rule_id INTEGER PRIMARY KEY, kind TEXT NOT NULL CHECK(kind IN ('CLASS','REPEAT','SPIKE')),
 name TEXT NOT NULL, version INTEGER NOT NULL CHECK(version>0), parameters_json TEXT NOT NULL,
 UNIQUE(name,version));
CREATE TABLE log_event (
 event_key INTEGER PRIMARY KEY, source_id INTEGER NOT NULL REFERENCES data_source,
 record_no INTEGER NOT NULL CHECK(record_no>0), windows_record_id INTEGER,
 occurred_utc TEXT NOT NULL, computer TEXT NOT NULL, channel TEXT NOT NULL, provider TEXT NOT NULL,
 event_id INTEGER NOT NULL CHECK(event_id BETWEEN 0 AND 65535), windows_level INTEGER NOT NULL,
 message TEXT, category_id INTEGER NOT NULL REFERENCES category, severity INTEGER NOT NULL,
 class_rule_id INTEGER REFERENCES rule, UNIQUE(source_id,record_no));
CREATE TABLE anomaly (
 anomaly_id INTEGER PRIMARY KEY, session_id INTEGER NOT NULL REFERENCES analysis_session,
 rule_id INTEGER NOT NULL REFERENCES rule, computer TEXT NOT NULL, start_utc TEXT NOT NULL,
 end_utc TEXT NOT NULL, observed_value REAL NOT NULL, reason TEXT NOT NULL, CHECK(start_utc<=end_utc));
CREATE TABLE anomaly_event (
 anomaly_id INTEGER NOT NULL REFERENCES anomaly, event_key INTEGER NOT NULL REFERENCES log_event,
 PRIMARY KEY(anomaly_id,event_key));
