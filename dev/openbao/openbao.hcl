# Local development and tests only. The unlock key and the platform's credentials are in this folder on purpose, so
# that a fresh checkout works. A real host follows docs/operations/openbao.md.
storage "raft" {
  path    = "/openbao/file"
  node_id = "dev"
}

listener "tcp" {
  address     = "0.0.0.0:8200"
  tls_disable = true
}

api_addr     = "http://127.0.0.1:8200"
cluster_addr = "http://127.0.0.1:8201"

# OpenBao unlocks itself with this key after every restart.
seal "static" {
  current_key_id = "dev-1"
  current_key    = "file:///openbao/config/seal.key"
}

# OpenBao runs these requests once, when its storage is empty.
initialize "platform" {
  request "enable-transit" {
    operation = "update"
    path      = "sys/mounts/transit"
    data      = { type = "transit" }
  }

  request "enable-approle" {
    operation = "update"
    path      = "sys/auth/approle"
    data      = { type = "approle" }
  }

  # The platform creates organisation keys and uses them. It can't read, change, rotate or delete one.
  request "platform-policy" {
    operation = "update"
    path      = "sys/policies/acl/platform"
    data = {
      policy = <<-POLICY
        path "transit/keys/+" { capabilities = ["create", "update"] }
        path "transit/datakey/plaintext/+" { capabilities = ["update"] }
        path "transit/decrypt/+" { capabilities = ["update"] }
      POLICY
    }
  }

  request "platform-role" {
    operation = "update"
    path      = "auth/approle/role/platform"
    data = {
      token_policies = ["platform"]
      token_ttl      = "1h"
      token_max_ttl  = "1h"
    }
  }

  request "platform-role-id" {
    operation = "update"
    path      = "auth/approle/role/platform/role-id"
    data      = { role_id = "deydotci-local" }
  }

  request "platform-secret-id" {
    operation = "update"
    path      = "auth/approle/role/platform/custom-secret-id"
    data      = { secret_id = "deydotci-local-secret" }
  }
}
