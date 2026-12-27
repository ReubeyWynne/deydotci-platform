# One node that unlocks itself with a key file on the same disk. Anyone who copies the disk can therefore open the confidential
# details. docs/operations/azure.md says what must change before the platform holds a customer's data.
storage "raft" {
  path    = "/openbao/file"
  node_id = "azure"
}

listener "tcp" {
  address         = "127.0.0.1:8200"
  tls_cert_file   = "/run/secrets/openbao/tls.crt"
  tls_key_file    = "/run/secrets/openbao/tls.key"
  tls_min_version = "tls13"
}

api_addr     = "https://127.0.0.1:8200"
cluster_addr = "https://127.0.0.1:8201"

seal "static" {
  current_key_id = "azure-1"
  current_key    = "file:///run/secrets/openbao/seal.key"
}

# OpenBao runs these requests once, when its storage is empty. They match dev/openbao/openbao.hcl, with credentials of this machine.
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
    data      = { role_id = "deydotci" }
  }

  request "platform-secret-id" {
    operation = "update"
    path      = "auth/approle/role/platform/custom-secret-id"
    data = {
      secret_id = {
        eval_type   = "string"
        eval_source = "file"
        path        = "/run/secrets/openbao/secret-id"
      }
    }
  }
}
