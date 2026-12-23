CREATE TABLE IF NOT EXISTS draft(
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL COLLATE TITLE CHECK(length(trim(name)) BETWEEN 1 AND 100),
    archived_utc TEXT,
    from_utc TEXT NOT NULL, to_utc TEXT NOT NULL CHECK(from_utc < to_utc));
CREATE UNIQUE INDEX IF NOT EXISTS active_name ON draft(name) WHERE archived_utc IS NULL;
CREATE TABLE IF NOT EXISTS entry(
    draft_id INTEGER NOT NULL REFERENCES draft(id) ON DELETE CASCADE,
    number INTEGER NOT NULL CHECK(number > 0),
    payload TEXT NOT NULL CHECK(json_valid(payload)
        AND json_extract(payload,'$.RecordNo') IS number
        AND json_extract(payload,'$.EventId') BETWEEN 0 AND 65535
        AND json_extract(payload,'$.Level') BETWEEN 0 AND 255),
    PRIMARY KEY(draft_id,number));

-- audit and history
CREATE TABLE IF NOT EXISTS audit(
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
    action TEXT NOT NULL, entity TEXT NOT NULL, object_id TEXT NOT NULL,
    result TEXT NOT NULL DEFAULT 'Успех', old_value TEXT, new_value TEXT);
CREATE INDEX IF NOT EXISTS audit_object ON audit(entity,object_id);

CREATE TRIGGER IF NOT EXISTS log_draft_insert AFTER INSERT ON draft
BEGIN
    INSERT INTO audit(action,entity,object_id,old_value,new_value)
    VALUES('Создание','Сеанс',NEW.id,NULL,json_object('Name',NEW.name,'From',NEW.from_utc,'To',NEW.to_utc));
END;

CREATE TRIGGER IF NOT EXISTS log_draft_update AFTER UPDATE ON draft
BEGIN
    INSERT INTO audit(action,entity,object_id,old_value,new_value)
    VALUES(CASE WHEN OLD.archived_utc IS NEW.archived_utc THEN 'Изменение'
                WHEN NEW.archived_utc IS NULL THEN 'Восстановление' ELSE 'Архивирование' END,
           'Сеанс',NEW.id,
           json_object('Name',OLD.name,'From',OLD.from_utc,'To',OLD.to_utc,'ArchivedUtc',OLD.archived_utc),
           json_object('Name',NEW.name,'From',NEW.from_utc,'To',NEW.to_utc,'ArchivedUtc',NEW.archived_utc));
END;

CREATE TRIGGER IF NOT EXISTS log_draft_delete AFTER DELETE ON draft
BEGIN
    INSERT INTO audit(action,entity,object_id,old_value,new_value)
    VALUES('Удаление','Сеанс',OLD.id,json_object('Name',OLD.name,'From',OLD.from_utc,'To',OLD.to_utc),NULL);
END;

CREATE TRIGGER IF NOT EXISTS log_entry_insert AFTER INSERT ON entry
BEGIN
    INSERT INTO audit(action,entity,object_id,old_value,new_value)
    VALUES('Создание','Событие',NEW.draft_id || '/' || NEW.number,NULL,NEW.payload);
END;

CREATE TRIGGER IF NOT EXISTS log_entry_update AFTER UPDATE ON entry
BEGIN
    INSERT INTO audit(action,entity,object_id,old_value,new_value)
    VALUES('Изменение','Событие',NEW.draft_id || '/' || NEW.number,OLD.payload,NEW.payload);
END;

CREATE TRIGGER IF NOT EXISTS log_entry_delete AFTER DELETE ON entry
BEGIN
    INSERT INTO audit(action,entity,object_id,old_value,new_value)
    VALUES('Удаление','Событие',OLD.draft_id || '/' || OLD.number,OLD.payload,NULL);
END;

CREATE TABLE IF NOT EXISTS saved_filter(
    name TEXT PRIMARY KEY COLLATE TITLE NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND 80),
    settings TEXT NOT NULL CHECK(json_valid(settings)));

-- Historical snapshots must survive source/profile deletion.
CREATE TABLE IF NOT EXISTS analysis_run(
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    started_utc TEXT NOT NULL, finished_utc TEXT,
    draft_id INTEGER NOT NULL, draft_name TEXT NOT NULL, profile_name TEXT,
    settings TEXT NOT NULL CHECK(json_valid(settings)),
    report_path TEXT NOT NULL,
    status TEXT NOT NULL CHECK(status IN ('RUNNING','DONE','FAILED')),
    result TEXT CHECK(json_valid(result) OR result IS NULL), error TEXT);
