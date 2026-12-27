#!/bin/bash
# PostgreSQL runs this once, when its storage is empty. Neither host can open the other's database.
set -euo pipefail
psql -v ON_ERROR_STOP=1 -v platform="$PLATFORM_PASSWORD" -v identity="$IDENTITY_PASSWORD" <<'SQL'
-- The platform creates a database for each organisation with dedicated storage.
CREATE ROLE platform LOGIN CREATEDB PASSWORD :'platform';
CREATE ROLE identity LOGIN PASSWORD :'identity';
CREATE DATABASE deydotci OWNER platform;
CREATE DATABASE identity OWNER identity;
REVOKE CONNECT ON DATABASE deydotci, identity, postgres FROM PUBLIC;
SQL
