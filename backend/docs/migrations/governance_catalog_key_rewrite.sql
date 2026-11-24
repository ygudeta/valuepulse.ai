-- Governance catalog key rewrite (roles + resource grants)
-- ---------------------------------------------------------------------------
-- Run ONLY after backup. Tune CASE / mapping lists to match production JSON.
-- Targets:
--   * "Roles"."Scopes"  (jsonb: scope key -> json array of permission keys)
--   * "ResourceGrantPermissions"."PermissionKey"
--
-- Operational reference script—not wired as an EF Core migration. Exercise on a DB copy.

BEGIN;

-- --- 1) ResourceGrantPermissions: safe 1:1 renames ----------------------------
UPDATE "ResourceGrantPermissions"
SET "PermissionKey" = CASE "PermissionKey"
    WHEN 'productsRead' THEN 'productsList'
    WHEN 'productsCreate' THEN 'productCreate'
    WHEN 'productsUpdate' THEN 'productUpdate'
    WHEN 'productsRequest' THEN 'productRequest'
    WHEN 'productsApprove' THEN 'productCertify'
    WHEN 'productsArchive' THEN 'productArchive'
    WHEN 'productsDelete' THEN 'productDelete'
    WHEN 'connectionsRead' THEN 'connectionsList'
    WHEN 'connectionsCreate' THEN 'connectionCreate'
    WHEN 'connectionsUpdate' THEN 'connectionUpdate'
    WHEN 'connectionsDelete' THEN 'connectionDelete'
    WHEN 'repositoryRead' THEN 'repositoriesList'
    WHEN 'analyticsRead' THEN 'biBoardsList'
    WHEN 'analyticsCreate' THEN 'biBoardCreate'
    WHEN 'analyticsUpdate' THEN 'biBoardUpdate'
    WHEN 'analyticsDelete' THEN 'biBoardDelete'
    WHEN 'jobsRead' THEN 'jobsList'
    WHEN 'jobsCreate' THEN 'jobUpdate'
    WHEN 'jobsUpdate' THEN 'jobUpdate'
    WHEN 'jobsDelete' THEN 'jobDelete'
    WHEN 'jobsRun' THEN 'jobRun'
    WHEN 'usersRead' THEN 'usersList'
    WHEN 'usersCreate' THEN 'userCreate'
    WHEN 'usersUpdate' THEN 'userUpdate'
    WHEN 'usersDelete' THEN 'userDelete'
    WHEN 'rolesRead' THEN 'rolesList'
    WHEN 'rolesCreate' THEN 'roleCreate'
    WHEN 'rolesUpdate' THEN 'roleUpdate'
    WHEN 'rolesDelete' THEN 'roleDelete'
    WHEN 'companyUpdate' THEN 'companyUpdateRead'
    ELSE "PermissionKey"
  END
WHERE "PermissionKey" IN (
    'productsRead','productsCreate','productsUpdate','productsRequest','productsApprove','productsArchive','productsDelete',
    'connectionsRead','connectionsCreate','connectionsUpdate','connectionsDelete',
    'repositoryRead',
    'analyticsRead','analyticsCreate','analyticsUpdate','analyticsDelete',
    'jobsRead','jobsCreate','jobsUpdate','jobsDelete','jobsRun',
    'usersRead','usersCreate','usersUpdate','usersDelete',
    'rolesRead','rolesCreate','rolesUpdate','rolesDelete',
    'companyUpdate'
);

-- Companion keys (e.g. productDetailsRead alongside productsList) require extra INSERT rows per grant—add manually if needed.

-- --- 2) Roles.Scopes ------------------------------------------------------------
CREATE OR REPLACE FUNCTION vp_governance_map_perm(scope_bucket text, perm text) RETURNS text[] AS $$
DECLARE
  s text := scope_bucket;
BEGIN
  IF s = 'resources' THEN s := 'connections'; END IF;
  IF s = 'repository' THEN s := 'repositories'; END IF;
  IF s = 'analytics' THEN s := 'bi'; END IF;

  IF s = 'products' THEN
    RETURN CASE perm
      WHEN 'productsRead' THEN ARRAY['productsList','productDetailsRead']::text[]
      WHEN 'productsCreate' THEN ARRAY['productCreate']::text[]
      WHEN 'productsUpdate' THEN ARRAY['productUpdate']::text[]
      WHEN 'productsRequest' THEN ARRAY['productRequest']::text[]
      WHEN 'productsApprove' THEN ARRAY['productCertify']::text[]
      WHEN 'productsArchive' THEN ARRAY['productArchive']::text[]
      WHEN 'productsDelete' THEN ARRAY['productDelete']::text[]
      ELSE ARRAY[perm]::text[]
    END;
  ELSIF s = 'connections' THEN
    RETURN CASE perm
      WHEN 'connectionsRead' THEN ARRAY['connectionsList','connectionDetailsRead']::text[]
      WHEN 'connectionsCreate' THEN ARRAY['connectionCreate']::text[]
      WHEN 'connectionsUpdate' THEN ARRAY['connectionUpdate']::text[]
      WHEN 'connectionsDelete' THEN ARRAY['connectionDelete']::text[]
      WHEN 'modelsRead' THEN ARRAY['aimodelsList']::text[]
      ELSE ARRAY[perm]::text[]
    END;
  ELSIF s = 'repositories' THEN
    RETURN CASE perm
      WHEN 'repositoryRead' THEN ARRAY['repositoriesList','repositoryDetailsRead']::text[]
      WHEN 'repositoryQuery' THEN ARRAY['repositoryQuery']::text[]
      ELSE ARRAY[perm]::text[]
    END;
  ELSIF s = 'bi' THEN
    RETURN CASE perm
      WHEN 'analyticsRead' THEN ARRAY['biBoardsList','biBoardDetailsRead']::text[]
      WHEN 'boardsRead' THEN ARRAY['biBoardsList','biBoardDetailsRead']::text[]
      ELSE ARRAY[perm]::text[]
    END;
  ELSIF s = 'jobs' THEN
    RETURN CASE perm
      WHEN 'jobsRead' THEN ARRAY['jobsList','jobDetailsRead']::text[]
      WHEN 'jobsCreate' THEN ARRAY['jobUpdate']::text[]
      WHEN 'jobsUpdate' THEN ARRAY['jobUpdate']::text[]
      WHEN 'jobsDelete' THEN ARRAY['jobDelete']::text[]
      WHEN 'jobsRun' THEN ARRAY['jobRun']::text[]
      ELSE ARRAY[perm]::text[]
    END;
  ELSIF s = 'efficiency' THEN
    IF perm IN ('clevelRead','seniorRead','adminRead','dashboardExport','dashboardShare','efficiencyPage') THEN
      RETURN ARRAY['efficiencyPage']::text[];
    END IF;
    RETURN ARRAY[perm]::text[];
  ELSIF s = 'threads' THEN
    RETURN CASE perm
      WHEN 'threadsCreate' THEN ARRAY['threadContinue']::text[]
      WHEN 'threadsUpdate' THEN ARRAY['threadUpdate']::text[]
      WHEN 'threadsDelete' THEN ARRAY['threadDelete']::text[]
      WHEN 'threadsShare' THEN ARRAY['threadShare']::text[]
      ELSE ARRAY[perm]::text[]
    END;
  ELSIF s = 'settings' THEN
    RETURN CASE
      WHEN perm LIKE 'users%' THEN CASE perm
        WHEN 'usersRead' THEN ARRAY['usersList','userDetailsRead']::text[]
        WHEN 'usersCreate' THEN ARRAY['userCreate']::text[]
        WHEN 'usersUpdate' THEN ARRAY['userUpdate']::text[]
        WHEN 'usersDelete' THEN ARRAY['userDelete']::text[]
        ELSE ARRAY[perm]::text[]
      END
      WHEN perm LIKE 'roles%' THEN CASE perm
        WHEN 'rolesRead' THEN ARRAY['rolesList','roleDetailsRead']::text[]
        WHEN 'rolesCreate' THEN ARRAY['roleCreate']::text[]
        WHEN 'rolesUpdate' THEN ARRAY['roleUpdate']::text[]
        WHEN 'rolesDelete' THEN ARRAY['roleDelete']::text[]
        ELSE ARRAY[perm]::text[]
      END
      WHEN perm LIKE 'company%' THEN ARRAY['companyUpdateRead']::text[]
      ELSE ARRAY[perm]::text[]
    END;
  ELSE
    RETURN ARRAY[perm]::text[];
  END IF;
END;
$$ LANGUAGE plpgsql IMMUTABLE;

CREATE OR REPLACE FUNCTION vp_governance_jsonb_unique_text_array(arr jsonb) RETURNS jsonb AS $$
BEGIN
  IF arr IS NULL OR jsonb_typeof(arr) <> 'array' THEN
    RETURN '[]'::jsonb;
  END IF;
  RETURN COALESCE((
    SELECT jsonb_agg(x ORDER BY x)
    FROM (SELECT DISTINCT jsonb_array_elements_text(arr) AS x) d
  ), '[]'::jsonb);
END;
$$ LANGUAGE plpgsql IMMUTABLE;

CREATE OR REPLACE FUNCTION vp_governance_migrate_role_scopes(src jsonb) RETURNS jsonb AS $$
DECLARE
  out_json jsonb := '{}'::jsonb;
  old_scope text;
  perms jsonb;
  perm text;
  mapped text[];
  new_scope text;
  bucket jsonb;
  m text;
BEGIN
  IF src IS NULL OR jsonb_typeof(src) <> 'object' THEN
    RETURN COALESCE(src, '{}'::jsonb);
  END IF;

  FOR old_scope, perms IN SELECT * FROM jsonb_each(src)
  LOOP
    IF jsonb_typeof(perms) <> 'array' THEN
      CONTINUE;
    END IF;

    IF old_scope = 'settings' THEN
      FOR perm IN SELECT jsonb_array_elements_text(perms)
      LOOP
        new_scope := CASE
          WHEN perm LIKE 'users%' THEN 'users'
          WHEN perm LIKE 'roles%' THEN 'roles'
          WHEN perm LIKE 'company%' THEN 'company'
          ELSE 'settings'
        END;
        mapped := vp_governance_map_perm('settings', perm);
        bucket := COALESCE(out_json->new_scope, '[]'::jsonb);
        FOREACH m IN ARRAY mapped
        LOOP
          IF NOT bucket @> to_jsonb(m) THEN
            bucket := bucket || to_jsonb(m);
          END IF;
        END LOOP;
        out_json := jsonb_set(out_json, ARRAY[new_scope], bucket, true);
      END LOOP;
    ELSE
      new_scope := CASE old_scope
        WHEN 'resources' THEN 'connections'
        WHEN 'repository' THEN 'repositories'
        WHEN 'analytics' THEN 'bi'
        ELSE old_scope
      END;
      bucket := '[]'::jsonb;
      FOR perm IN SELECT jsonb_array_elements_text(perms)
      LOOP
        mapped := vp_governance_map_perm(new_scope, perm);
        FOREACH m IN ARRAY mapped
        LOOP
          IF NOT bucket @> to_jsonb(m) THEN
            bucket := bucket || to_jsonb(m);
          END IF;
        END LOOP;
      END LOOP;
      bucket := COALESCE(out_json->new_scope, '[]'::jsonb) || bucket;
      bucket := vp_governance_jsonb_unique_text_array(bucket);
      out_json := jsonb_set(out_json, ARRAY[new_scope], bucket, true);
    END IF;
  END LOOP;

  RETURN out_json;
END;
$$ LANGUAGE plpgsql;

UPDATE "Roles"
SET "Scopes" = vp_governance_migrate_role_scopes(COALESCE("Scopes"::jsonb, '{}'::jsonb));

DROP FUNCTION IF EXISTS vp_governance_migrate_role_scopes(jsonb);
DROP FUNCTION IF EXISTS vp_governance_jsonb_unique_text_array(jsonb);
DROP FUNCTION IF EXISTS vp_governance_map_perm(text, text);

COMMIT;
