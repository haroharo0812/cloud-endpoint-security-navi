-- クラウド接続セキュリティナビ: 履歴の保存先 (SQL Server)
-- アプリの「SQL Server を準備」ボタンでも同じ内容を流す。何度流しても壊れない (無い表だけ作る)。
-- データベースはアプリが接続文字列の Database= の名前で作る (既定 CloudSecNaviDb)。
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;

IF OBJECT_ID(N'dbo.t_download', N'U') IS NULL
BEGIN
    -- 手動ダウンロード 1 回分。本文は GZip で圧縮して content_gzip に持つ
    CREATE TABLE dbo.t_download (
        download_id        BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_download PRIMARY KEY,
        source_id          NVARCHAR(200)  NOT NULL,
        source_name        NVARCHAR(400)  NOT NULL,
        source_kind        NVARCHAR(40)   NOT NULL,
        url                NVARCHAR(2000) NOT NULL,
        fetched_at         DATETIMEOFFSET(3) NOT NULL,
        http_status        INT            NOT NULL,
        content_type       NVARCHAR(200)  NOT NULL,
        byte_size          BIGINT         NOT NULL,
        sha256             CHAR(64)       NOT NULL,
        prev_sha256        CHAR(64)       NULL,
        change_kind        NVARCHAR(20)   NOT NULL,   -- 初回 / 変化なし / 変化あり / 要確認 / 失敗
        summary            NVARCHAR(2000) NOT NULL,
        error_message      NVARCHAR(2000) NULL,
        operator_name      NVARCHAR(200)  NOT NULL,
        machine_name       NVARCHAR(200)  NOT NULL,
        definition_version INT            NOT NULL,
        item_count         INT            NOT NULL CONSTRAINT df_t_download_item DEFAULT (0),
        new_item_count     INT            NOT NULL CONSTRAINT df_t_download_new DEFAULT (0),
        matched_count      INT            NOT NULL CONSTRAINT df_t_download_matched DEFAULT (0),
        fact_total         INT            NOT NULL CONSTRAINT df_t_download_fact_total DEFAULT (0),
        fact_missing       INT            NOT NULL CONSTRAINT df_t_download_fact_missing DEFAULT (0),
        content_gzip       VARBINARY(MAX) NULL
    );
    CREATE INDEX ix_t_download_source ON dbo.t_download (source_id, fetched_at DESC) INCLUDE (http_status, sha256, change_kind);
END;

IF OBJECT_ID(N'dbo.t_fact_check', N'U') IS NULL
BEGIN
    -- 公式ページの一節 (anchor) を探した結果
    CREATE TABLE dbo.t_fact_check (
        fact_check_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_fact_check PRIMARY KEY,
        download_id   BIGINT        NOT NULL CONSTRAINT fk_t_fact_check_download REFERENCES dbo.t_download (download_id) ON DELETE CASCADE,
        fact_id       NVARCHAR(200) NOT NULL,
        pattern_id    NVARCHAR(200) NOT NULL,
        url           NVARCHAR(2000) NOT NULL,
        found         BIT           NOT NULL,
        nearest       NVARCHAR(MAX) NULL      -- 見つからないときの候補行 (改行区切り)
    );
    CREATE INDEX ix_t_fact_check_download ON dbo.t_fact_check (download_id);
    CREATE INDEX ix_t_fact_check_fact ON dbo.t_fact_check (fact_id, download_id DESC);
END;

IF OBJECT_ID(N'dbo.t_feed_item', N'U') IS NULL
BEGIN
    -- 更新情報・脆弱性情報の項目 (新着か、方式に関係するものだけ残す)
    CREATE TABLE dbo.t_feed_item (
        feed_item_id     BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_feed_item PRIMARY KEY,
        download_id      BIGINT         NOT NULL CONSTRAINT fk_t_feed_item_download REFERENCES dbo.t_download (download_id) ON DELETE CASCADE,
        item_key         NVARCHAR(400)  NOT NULL,
        title            NVARCHAR(2000) NOT NULL,
        link             NVARCHAR(2000) NOT NULL,
        published_at     DATETIMEOFFSET(3) NULL,
        summary          NVARCHAR(MAX)  NOT NULL,
        category         NVARCHAR(400)  NOT NULL,
        severity         NVARCHAR(200)  NOT NULL,
        matched_patterns NVARCHAR(2000) NOT NULL,   -- 方式 id をカンマ区切り
        matched_keywords NVARCHAR(2000) NOT NULL,
        is_new           BIT            NOT NULL
    );
    CREATE INDEX ix_t_feed_item_download ON dbo.t_feed_item (download_id);
END;

IF OBJECT_ID(N'dbo.t_definition_version', N'U') IS NULL
BEGIN
    -- 定義の版 (手動で取り込み・編集したときだけ増える)
    CREATE TABLE dbo.t_definition_version (
        definition_version_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_definition_version PRIMARY KEY,
        version_no    INT            NOT NULL,
        applied_at    DATETIMEOFFSET(3) NOT NULL,
        operator_name NVARCHAR(200)  NOT NULL,
        action_name   NVARCHAR(100)  NOT NULL,
        reason        NVARCHAR(2000) NOT NULL,
        summary       NVARCHAR(MAX)  NOT NULL,
        sha256        CHAR(64)       NOT NULL,
        definition_json NVARCHAR(MAX) NOT NULL
    );
    CREATE INDEX ix_t_definition_version_at ON dbo.t_definition_version (applied_at DESC);
END;

IF OBJECT_ID(N'dbo.t_assessment', N'U') IS NULL
BEGIN
    -- セキュリティ評価 (対策のチェック結果)
    CREATE TABLE dbo.t_assessment (
        assessment_id    BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_assessment PRIMARY KEY,
        pattern_id       NVARCHAR(200)  NOT NULL,
        pattern_name     NVARCHAR(400)  NOT NULL,
        saved_at         DATETIMEOFFSET(3) NOT NULL,
        operator_name    NVARCHAR(200)  NOT NULL,
        score            INT            NOT NULL,
        max_score        INT            NOT NULL,
        missing_required INT            NOT NULL,
        checked_controls NVARCHAR(MAX)  NOT NULL,   -- 対策 id をカンマ区切り
        note             NVARCHAR(2000) NOT NULL
    );
    CREATE INDEX ix_t_assessment_pattern ON dbo.t_assessment (pattern_id, saved_at DESC);
END;

IF OBJECT_ID(N'dbo.t_operation_log', N'U') IS NULL
BEGIN
    -- 操作の記録
    CREATE TABLE dbo.t_operation_log (
        operation_id  BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_operation_log PRIMARY KEY,
        at_time       DATETIMEOFFSET(3) NOT NULL,
        operator_name NVARCHAR(200)  NOT NULL,
        machine_name  NVARCHAR(200)  NOT NULL,
        action_name   NVARCHAR(200)  NOT NULL,
        detail        NVARCHAR(MAX)  NOT NULL
    );
    CREATE INDEX ix_t_operation_log_at ON dbo.t_operation_log (at_time DESC);
END;
