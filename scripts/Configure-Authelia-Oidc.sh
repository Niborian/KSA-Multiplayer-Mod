#!/bin/sh
set -eu

config="${AUTHELIA_CONFIG_PATH:-/config/configuration.yml}"
container="${AUTHELIA_CONTAINER:-authelia}"
stamp="$(date +%Y%m%d-%H%M%S)"
backup="${config}.bak-${stamp}-ksa-oidc"
candidate="$(mktemp)"
private_key="$(mktemp)"

cleanup() {
  rm -f "$candidate" "$private_key"
}
trap cleanup EXIT

if grep -q '^identity_providers:' "$config"; then
  echo "Authelia already contains identity_providers; refusing to append a duplicate."
  exit 1
fi

cp "$config" "$backup"
cp "$config" "$candidate"
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out "$private_key" 2>/dev/null
hmac_secret="$(openssl rand -hex 64)"

{
  printf '\nidentity_providers:\n'
  printf '  oidc:\n'
  printf '    lifespans:\n'
  printf '      custom:\n'
  printf '        ksa_persistent:\n'
  printf "          refresh_token: '365 days'\n"
  printf "    hmac_secret: '%s'\n" "$hmac_secret"
  printf '    jwks:\n'
  printf "      - key_id: 'ksa-rs256'\n"
  printf "        algorithm: 'RS256'\n"
  printf "        use: 'sig'\n"
  printf '        key: |\n'
  sed 's/^/          /' "$private_key"
  printf '    clients:\n'
  printf "      - client_id: 'ksa-multiplayer'\n"
  printf "        client_name: 'KSA Multiplayer'\n"
  printf "        lifespan: 'ksa_persistent'\n"
  printf '        public: true\n'
  printf "        authorization_policy: 'one_factor'\n"
  printf '        require_pkce: true\n'
  printf "        pkce_challenge_method: 'S256'\n"
  printf '        redirect_uris:\n'
  printf "          - 'http://127.0.0.1:43119/callback'\n"
  printf '        scopes:\n'
  printf "          - 'openid'\n"
  printf "          - 'profile'\n"
  printf "          - 'email'\n"
  printf "          - 'groups'\n"
  printf "          - 'offline_access'\n"
  printf '        response_types:\n'
  printf "          - 'code'\n"
  printf '        grant_types:\n'
  printf "          - 'authorization_code'\n"
  printf "          - 'urn:ietf:params:oauth:grant-type:device_code'\n"
  printf "          - 'refresh_token'\n"
  printf "        access_token_signed_response_alg: 'none'\n"
  printf "        userinfo_signed_response_alg: 'none'\n"
  printf "        token_endpoint_auth_method: 'none'\n"
} >> "$candidate"

chown --reference="$config" "$candidate"
chmod --reference="$config" "$candidate"
cp "$candidate" "$config"

if ! docker exec "$container" authelia config validate --config /config/configuration.yml; then
  cp "$backup" "$config"
  echo "Validation failed; restored $backup"
  exit 1
fi

docker restart "$container" >/dev/null
echo "Authelia OIDC configured; backup: $backup"
