#!/usr/bin/env bash
set -euo pipefail

project_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
editor_version="$(awk '/^m_EditorVersion:/ {print $2; exit}' "$project_dir/ProjectSettings/ProjectVersion.txt")"
unity_editor="${UNITY_EDITOR:-/Applications/Unity/Hub/Editor/$editor_version/Unity.app/Contents/MacOS/Unity}"

if [[ ! -x "$unity_editor" ]]; then
    printf 'Unity %s is required. Set UNITY_EDITOR to the Unity executable.\n' "$editor_version" >&2
    exit 1
fi

results_dir="$(mktemp -d "${TMPDIR:-/tmp}/vr-road-builder-tests.XXXXXX")"
printf 'Unity test output: %s\n' "$results_dir"
"$unity_editor" -batchmode -nographics -projectPath "$project_dir" \
    -runTests -testPlatform EditMode -testResults "$results_dir/editmode.xml" \
    -logFile "$results_dir/unity.log" "$@"

if [[ ! -s "$results_dir/editmode.xml" ]]; then
    printf 'Unity produced no test results. See %s/unity.log\n' "$results_dir" >&2
    exit 1
fi
