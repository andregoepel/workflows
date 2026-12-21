#!/usr/bin/env bash
# Runs as root on the Sonar host: rotate-tokens.sh LIBRARY PROJECT issue|show-scanner|show-verifier|complete
# LIBRARY is the host's private operator library; docs/sonar-maintenance.md lists what it must provide.
set -euo pipefail
umask 077

new_token_name() { jq -er '.name' "$pending/$1.json"; }

status_with() {
    local token
    token=$(<"$1")
    printf 'header = "Authorization: Bearer %s"\n' "$token" |
        curl --config - --silent --show-error --connect-timeout 10 --max-time 20 --proto '=https' \
            --output /dev/null --write-out '%{http_code}' "$BASE_URL/api/$2"
}

allowed_endpoint() {
    if [[ $1 == scanner ]]; then
        echo "settings/values?component=$project"
    else
        echo "project_analyses/search?project=$project&ps=1"
    fi
}

denied_endpoint() {
    if [[ $1 == scanner ]]; then
        echo "ce/component?component=$project"
    else
        echo "permissions/users?projectKey=$project&ps=1"
    fi
}

host_copy() {
    if [[ $1 == scanner ]]; then
        echo "$ROOT/secrets/$project/analysis-token"
    else
        echo "$ROOT/secrets/$project/verifier-token"
    fi
}

admin_revoke() {
    api user_tokens/revoke /dev/null --data-urlencode "login=$project-$1" --data-urlencode "name=$2"
}

list_tokens() { api "user_tokens/search?login=$project-$1" "$2"; }

generate_scanner_token() {
    # SonarQube lets only the scanner itself request its project analysis token.
    local bootstrap="$project-bootstrap-$stamp"
    api user_tokens/generate "$pending/response.json" --data-urlencode "login=$project-scanner" \
        --data-urlencode "name=$bootstrap" --data-urlencode 'type=USER_TOKEN' \
        --data-urlencode "expirationDate=$(date -u -d '+1 day' +%F)"
    jq -r '"header = \"Authorization: Bearer \(.token)\""' "$pending/response.json" |
        curl --config - --fail --silent --show-error --connect-timeout 10 --max-time 30 --proto '=https' \
            --request POST --data-urlencode "name=$1" --data-urlencode 'type=PROJECT_ANALYSIS_TOKEN' \
            --data-urlencode "projectKey=$project" --data-urlencode "expirationDate=$expires" \
            --output "$pending/scanner-response.json" "$BASE_URL/api/user_tokens/generate"
    mv -- "$pending/scanner-response.json" "$pending/response.json"
    admin_revoke scanner "$bootstrap"
}

generate_verifier_token() {
    api user_tokens/generate "$pending/response.json" --data-urlencode "login=$project-verifier" \
        --data-urlencode "name=$1" --data-urlencode 'type=USER_TOKEN' --data-urlencode "expirationDate=$expires"
}

discard_failed_issue() {
    local code=$? role
    trap - EXIT
    if (( code != 0 )); then
        for role in scanner verifier; do
            admin_revoke "$role" "$project-rotation-$stamp-$role" || true
        done
        admin_revoke scanner "$project-bootstrap-$stamp" || true
        rm -rf -- "$pending"
        printf '%s: issuing failed; tokens created by this attempt were revoked.\n' "$project" >&2
    fi
    exit "$code"
}

issue() {
    local role name previous
    if [[ -f $pending/issued ]]; then
        printf '%s: reusing the replacement tokens issued earlier.\n' "$project"
        return
    fi
    [[ ! -e $pending ]] || fail "$project: incomplete rotation state; inspect it first."
    mkdir -p "$ROOT/secrets/rotation-pending"
    mkdir -m 700 "$pending"
    trap discard_failed_issue EXIT
    for role in scanner verifier; do
        list_tokens "$role" "$pending/$role-previous.json"
        previous=$(host_copy "$role")
        [[ ! -f $previous ]] || cp -- "$previous" "$pending/$role-previous-token"
        name="$project-rotation-$stamp-$role"
        "generate_${role}_token" "$name"
        jq -er '.token' "$pending/response.json" > "$pending/$role-token"
        jq --arg name "$name" --arg expires "$expires" -n '{name:$name,expires:$expires}' > "$pending/$role.json"
        rm -f -- "$pending/response.json"
        [[ $(status_with "$pending/$role-token" "$(allowed_endpoint "$role")") == 200 ]] ||
            fail "$project: replacement $role token lacks its required access."
        [[ $(status_with "$pending/$role-token" "$(denied_endpoint "$role")") == 403 ]] ||
            fail "$project: replacement $role token has unexpected access."
    done
    : > "$pending/issued"
    trap - EXIT
    printf '%s: replacement tokens issued (expire %s); previous tokens stay valid.\n' "$project" "$expires"
}

show() {
    [[ -f $pending/issued ]] || fail "$project: no replacement tokens issued."
    cat -- "$pending/$1-token"
}

complete() {
    local role target old names
    [[ -f $pending/issued ]] || fail "$project: no replacement tokens issued."
    for role in scanner verifier; do
        [[ $(status_with "$pending/$role-token" "$(allowed_endpoint "$role")") == 200 ]] ||
            fail "$project: replacement $role token is not accepted."
    done
    for role in scanner verifier; do
        target=$(host_copy "$role")
        if [[ -f $target ]]; then
            cp -- "$pending/$role-token" "$target.new"
            chmod 400 "$target.new"
            mv -T -- "$target.new" "$target"
        fi
        names=$(jq -r '.userTokens[].name' "$pending/$role-previous.json")
        while IFS= read -r old; do
            [[ -z $old ]] || admin_revoke "$role" "$old"
        done <<< "$names"
        if [[ -f $pending/$role-previous-token ]]; then
            [[ $(status_with "$pending/$role-previous-token" "$(allowed_endpoint "$role")") == 401 ]] ||
                fail "$project: previous $role token was not rejected."
        fi
        list_tokens "$role" "$pending/$role-current.json"
        jq -e --arg name "$(new_token_name "$role")" '[.userTokens[].name] == [$name]' "$pending/$role-current.json" \
            > /dev/null || fail "$project: unexpected tokens remain for $project-$role."
    done
    jq -s --arg at "$(date -u +%FT%TZ)" '{completedAt:$at,tokens:.}' "$pending/scanner.json" "$pending/verifier.json" |
        atomic_json "$STATE/token-rotation-$project.json"
    rm -rf -- "$pending"
    printf '%s: complete; previous tokens are revoked.\n' "$project"
}

main() {
    [[ $# == 3 ]] || { echo 'Usage: rotate-tokens.sh LIBRARY PROJECT issue|show-scanner|show-verifier|complete' >&2; exit 2; }
    # shellcheck source=/dev/null
    source "$1"
    project=$2
    [[ $project =~ ^[a-z][a-z0-9-]*$ ]] || fail 'Invalid project key.'
    pending="$ROOT/secrets/rotation-pending/$project"
    stamp=$(date -u +%Y%m%d%H%M%S)
    expires=$(date -u -d '+90 days' +%F)
    exec 9> "${SONAR_OPERATIONS_LOCK:-/run/lock/sonarqube-operations.lock}"
    flock --timeout 120 9 || fail 'Another Sonar operation is active.'
    case "$3" in
        issue | complete) "$3" ;;
        show-scanner | show-verifier) show "${3#show-}" ;;
        *) fail 'Unknown step.' ;;
    esac
}

main "$@"
