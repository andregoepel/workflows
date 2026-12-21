#!/usr/bin/env bash
# Offline contract tests for rotate-tokens.sh against a stand-in Sonar API.
set -euo pipefail
script="$(cd "$(dirname "$0")" && pwd)/rotate-tokens.sh"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
export SONAR_OPERATIONS_LOCK="$work/lock"

cat > "$work/library.sh" <<'LIB'
ROOT=$TEST_ROOT STATE=$TEST_ROOT/state BASE_URL=https://sonar.invalid
fail() { printf '%s\n' "$*" >&2; exit 1; }
atomic_json() { cat > "$1"; }
api() {
    local endpoint=$1 output=$2 argument login='' name=''
    shift 2
    for argument in "$@"; do
        case "$argument" in login=*) login=${argument#login=} ;; name=*) name=${argument#name=} ;; esac
    done
    case "$endpoint" in
        user_tokens/search*) jq -Rn '{userTokens:[inputs|split(" ")|{name:.[0]}]}' < "$ROOT/db/${endpoint#*login=}" > "$output" ;;
        user_tokens/generate) mock_generate "$login" "$name" "$output" ;;
        user_tokens/revoke) sed -i "/^$name /d" "$ROOT/db/$login" ;;
    esac
}
mock_generate() {
    local token="new_$RANDOM$RANDOM$RANDOM"
    printf '%s %s\n' "$2" "$token" >> "$ROOT/db/$1"
    printf '{"token":"%s"}' "$token" > "$3"
}
curl() {
    local config output='' name='' url='' probe='' token login project role
    config=$(cat)
    while (( $# )); do
        case "$1" in
            --output) output=$2; shift ;;
            --write-out) probe=1; shift ;;
            --data-urlencode) [[ $2 != name=* ]] || name=${2#name=}; shift ;;
            https://*) url=$1 ;;
        esac
        shift
    done
    token=${config#*Bearer }
    token=${token%\"}
    login=$(cd "$ROOT/db" && grep -l " $token\$" -- * || true)
    if [[ -z $login ]]; then
        [[ -n $probe ]] && printf 401
        return
    fi
    if [[ -z $probe ]]; then mock_generate "$login" "$name" "$output"; return; fi
    project=${login%-*} role=${login##*-}
    case "$role $url" in
        "scanner "*"settings/values?component=$project") printf 200 ;;
        "verifier "*"project_analyses/search?project=$project&"*) printf '%s' "${TEST_VERIFIER_STATUS:-200}" ;;
        "verifier "*"permissions/users?"*) printf '%s' "${TEST_VERIFIER_ADMIN_STATUS:-403}" ;;
        *) printf 403 ;;
    esac
}
LIB

passed=0
reset_host() {
    export TEST_ROOT="$work/host"
    rm -rf "$TEST_ROOT"
    mkdir -p "$TEST_ROOT/db" "$TEST_ROOT/state" "$TEST_ROOT/secrets/sample"
    printf 'old-main old_scan\nold-publish other_scan\n' > "$TEST_ROOT/db/sample-scanner"
    printf 'old-main old_verify\nold-publish other_verify\n' > "$TEST_ROOT/db/sample-verifier"
}
add_host_copies() {
    echo old_scan > "$TEST_ROOT/secrets/sample/analysis-token"
    echo old_verify > "$TEST_ROOT/secrets/sample/verifier-token"
}
rotate() { bash "$script" "$work/library.sh" sample "$1"; }
names() { cut -d' ' -f1 "$TEST_ROOT/db/sample-$1" | sed -E 's/-[0-9]{14}-/-STAMP-/' | paste -sd, -; }
expect() {
    [[ $2 == "$3" ]] || { printf 'FAILED %s: expected <%s>, got <%s>\n' "$1" "$2" "$3" >&2; exit 1; }
    passed=$((passed + 1))
}
expect_failure() {
    if rotate "$2" > /dev/null 2>&1; then printf 'FAILED %s: step succeeded\n' "$1" >&2; exit 1; fi
    passed=$((passed + 1))
}

reset_host
add_host_copies
rotate issue > /dev/null
expect 'issue keeps previous tokens' 'old-main,old-publish,sample-rotation-STAMP-scanner' "$(names scanner)"
expect 'issue leaves the host copy alone' old_scan "$(cat "$TEST_ROOT/secrets/sample/analysis-token")"
first=$(rotate show-scanner)
rotate issue > /dev/null
expect 'issue is resumable' "$first" "$(rotate show-scanner)"
rotate complete > /dev/null
expect 'complete leaves one scanner token' 'sample-rotation-STAMP-scanner' "$(names scanner)"
expect 'complete leaves one verifier token' 'sample-rotation-STAMP-verifier' "$(names verifier)"
expect 'complete replaces the host copy' "$first" "$(cat "$TEST_ROOT/secrets/sample/analysis-token")"
expect 'complete removes pending values' '' "$(ls "$TEST_ROOT/secrets/rotation-pending")"
expect 'record holds no token value' 0 "$(grep -c "$first" "$TEST_ROOT/state/token-rotation-sample.json" || true)"

reset_host
rotate issue > /dev/null
rotate complete > /dev/null
expect 'no host copy is created for consumers without one' '' "$(ls "$TEST_ROOT/secrets/sample")"

reset_host
TEST_VERIFIER_STATUS=403 expect_failure 'missing access is rejected' issue
expect 'failed issue revokes its scanner token' 'old-main,old-publish' "$(names scanner)"
expect 'failed issue revokes its verifier token' 'old-main,old-publish' "$(names verifier)"
TEST_VERIFIER_ADMIN_STATUS=200 expect_failure 'excess access is rejected' issue
expect 'excess access leaves previous tokens' 'old-main,old-publish' "$(names verifier)"

reset_host
expect_failure 'complete needs issued tokens' complete
rotate issue > /dev/null
TEST_VERIFIER_STATUS=401 expect_failure 'complete checks replacements before revoking' complete
expect 'rejected replacement keeps previous tokens' 'old-main,old-publish,sample-rotation-STAMP-scanner' "$(names scanner)"
printf 'late late_token\n' >> "$TEST_ROOT/db/sample-scanner"
expect_failure 'tokens created meanwhile are reported' complete

printf '%d host rotation checks passed.\n' "$passed"
