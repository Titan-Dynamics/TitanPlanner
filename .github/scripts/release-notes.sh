#!/usr/bin/env bash
# Release notes for the releases main.yml publishes, measured from the last
# TitanPlanner-* release. The fork's own changes are listed first: each commit,
# and each pull request merged from a branch of its own as one line, its commits
# in a collapsed section after them. The ArduPilot/MissionPlanner commits brought
# in by upstream syncs follow in a collapsed section.
#
#   release-notes.sh <development|master> [notes.md] [ChangeLog.txt]
#
#   development  what this build has that the newest release doesn't, so the
#                notes read as the next release's would. That release need not
#                be an ancestor: master can carry commits development lacks,
#                such as README edits made on GitHub.
#   master       since the newest TitanPlanner-* tag that is an ancestor of HEAD,
#                skipping a tag on HEAD itself (a re-run of a released commit)
#
# notes.md is the GitHub release body; ChangeLog.txt is the plain-text copy the
# in-app updater links to. With no output files the Markdown is printed, so a
# local run previews the notes. Needs the full commit graph, the tags, and
# UPSTREAM_REF (default upstream/master) to split out upstream's commits.
set -euo pipefail

channel=${1:?usage: release-notes.sh <development|master> [notes.md] [ChangeLog.txt]}
md_out=${2:-}
txt_out=${3:-}
repo_url=${REPO_URL:-${GITHUB_SERVER_URL:-https://github.com}/${GITHUB_REPOSITORY:-Titan-Dynamics/TitanPlanner}}
upstream_ref=${UPSTREAM_REF:-upstream/master}
upstream_slug=${UPSTREAM_SLUG:-ArduPilot/MissionPlanner}
title=${RELEASE_TITLE:-}
max=150

head=$(git rev-parse HEAD)
base=
since_md=
since_txt=

# since <tag>: measure from that release
since() {
  base=$(git rev-parse "$1^{commit}")
  since_md="[${1/-/ }]($repo_url/releases/tag/$1)"
  since_txt=${1/-/ }
}

case $channel in
  development)
    tag=$(git tag -l 'TitanPlanner-*' --sort=-v:refname | head -n 1)
    [ -z "$tag" ] || since "$tag"
    ;;
  master)
    for tag in $(git tag -l 'TitanPlanner-*' --sort=-v:refname); do
      commit=$(git rev-parse "$tag^{commit}")
      if [ "$commit" != "$head" ] && git merge-base --is-ancestor "$commit" "$head"; then
        since "$tag"
        break
      fi
    done
    ;;
  *)
    echo "unknown channel: $channel" >&2
    exit 2
    ;;
esac

# "<sha>\t<subject>" per commit, oldest first
commits() { git log --no-merges --reverse --format='%H%x09%s' "$@"; }

# where the fork's changes stop: the release measured from, and upstream's history
stop=()
[ -n "$base" ] && stop+=("^$base")
has_upstream=
if git rev-parse -q --verify "$upstream_ref^{commit}" >/dev/null; then
  has_upstream=1
  stop+=("^$upstream_ref")
fi

# changes <tip> [^exclude...]: the fork's changes along tip's first parents,
# oldest first. A commit is "c\t<sha>\t<subject>"; a pull request merged from a
# branch of its own is one change, "p\t<sha>\t<number>\t<title>" (GitHub's merge
# commit has the title under its subject). Any other merge (upstream, a release
# from development, one made locally) is opened into the changes it brought.
changes() {
  local sha parents subject branch number title
  local -a ps
  while IFS=$'\t' read -r sha parents subject; do
    read -r -a ps <<<"$parents"
    if [ ${#ps[@]} -lt 2 ]; then
      printf 'c\t%s\t%s\n' "$sha" "$subject"
      continue
    fi
    title=
    if [[ $subject =~ ^Merge\ pull\ request\ \#([0-9]+)\ from\ [^/]+/(.+)$ ]]; then
      number=${BASH_REMATCH[1]}
      branch=${BASH_REMATCH[2]}
      if [ "$branch" != development ] && [ "$branch" != master ]; then
        title=$(git log -1 --format=%b "$sha" | sed -n '/[^[:space:]]/{p;q;}')
        [ -n "$title" ] || title=$branch
      fi
    elif [[ $subject =~ ^Merge\ PR\ \#([0-9]+):\ (.+)$ ]]; then
      number=${BASH_REMATCH[1]}
      title=${BASH_REMATCH[2]}
    fi
    if [ -n "$title" ]; then
      printf 'p\t%s\t%s\t%s\n' "$sha" "$number" "$title"
    else
      changes "${ps[1]}" "^${ps[0]}"
    fi
  done < <(git log --first-parent --reverse --format='%H%x09%P%x09%s' "$@" ${stop[@]+"${stop[@]}"})
}

fork=()
upstream=()
mapfile -t fork < <(changes "$head")
if [ -n "$has_upstream" ]; then
  # Upstream commits HEAD now contains that base did not. Skipped for a first
  # release, where it would be the whole of upstream's history.
  merged=$(git merge-base --all "$head" "$upstream_ref" || true)
  if [ -n "$base" ] && [ -n "$merged" ]; then
    mapfile -t upstream < <(commits $merged "^$base")
  fi
fi

# list <md|txt> <entries...>: one bullet per commit, capped at $max
list() {
  local format=$1 n=0 entry sha bullet=-
  shift
  [ "$format" = md ] || bullet='*'
  for entry in "$@"; do
    if [ $((n++)) -eq $max ]; then
      printf -- '%s ...and %d more, see the full diff\n' "$bullet" $(($# - max))
      break
    fi
    sha=${entry%%$'\t'*}
    if [ "$format" = md ]; then
      printf -- '- %s ([%s](%s/commit/%s))\n' "${entry#*$'\t'}" "${sha:0:7}" "$repo_url" "$sha"
    else
      printf -- '* %s (%s)\n' "${entry#*$'\t'}" "${sha:0:7}"
    fi
  done
}

# list_changes <md|txt> <changes...>: one bullet per commit or pull request,
# capped at $max
list_changes() {
  local format=$1 n=0 entry kind sha rest number bullet=-
  shift
  [ "$format" = md ] || bullet='*'
  for entry in "$@"; do
    if [ $((n++)) -eq $max ]; then
      printf -- '%s ...and %d more, see the full diff\n' "$bullet" $(($# - max))
      break
    fi
    IFS=$'\t' read -r kind sha rest <<<"$entry"
    if [ "$kind" = p ]; then
      number=${rest%%$'\t'*}
      if [ "$format" = md ]; then
        printf -- '- %s ([#%s](%s/pull/%s))\n' "${rest#*$'\t'}" "$number" "$repo_url" "$number"
      else
        printf -- '* %s (#%s)\n' "${rest#*$'\t'}" "$number"
      fi
    else
      list "$format" "$sha"$'\t'"$rest"
    fi
  done
}

# each pull request's commits, collapsed, after the list
pull_commits() {
  local entry kind sha number title count
  local -a pr
  for entry in "$@"; do
    IFS=$'\t' read -r kind sha number title <<<"$entry"
    [ "$kind" = p ] || continue
    mapfile -t pr < <(commits "$sha^2" "^$sha^1" ${stop[@]+"${stop[@]}"})
    [ ${#pr[@]} -gt 0 ] || continue
    count="${#pr[@]} commit"
    [ ${#pr[@]} -eq 1 ] || count+=s
    printf '\n<details>\n<summary>%s in #%s</summary>\n\n' "$count" "$number"
    list md "${pr[@]}" | md_escape
    printf '\n</details>\n'
  done
}

# Commit subjects are not Markdown: keep List<T> and *.param literal
md_escape() { sed -e 's/&/\&amp;/g' -e 's/</\&lt;/g' -e 's/>/\&gt;/g' -e 's/\*/\\*/g'; }
# Upstream's "(#1234)" is an ArduPilot/MissionPlanner PR, not one of ours
md_upstream_refs() { sed -E "s,(^|[^[:alnum:]_/])#([0-9]+),\\1$upstream_slug#\\2,g"; }

if [ -z "$base" ]; then
  intro_md="First release."
  intro_txt=$intro_md
elif [ ${#fork[@]} -eq 0 ] && [ ${#upstream[@]} -eq 0 ]; then
  intro_md="No new commits since $since_md."
  intro_txt="No new commits since $since_txt."
else
  intro_md="Changes since $since_md."
  intro_txt="Changes since $since_txt."
fi
upstream_count="${#upstream[@]} commit"
[ ${#upstream[@]} -eq 1 ] || upstream_count+=s

if [ -n "$md_out" ]; then exec 3>"$md_out"; else exec 3>&1; fi
{
  echo "$intro_md"
  if [ ${#fork[@]} -gt 0 ]; then
    printf '\n### TitanPlanner\n\n'
    list_changes md "${fork[@]}" | md_escape
    pull_commits "${fork[@]}"
  fi
  if [ ${#upstream[@]} -gt 0 ]; then
    printf '\n### Upstream Mission Planner\n\n'
    echo "Merged $upstream_count from [$upstream_slug](https://github.com/$upstream_slug)."
    printf '\n<details>\n<summary>Show upstream commits</summary>\n\n'
    list md "${upstream[@]}" | md_escape | md_upstream_refs
    printf '\n</details>\n'
  fi
  if [ -n "$base" ] && [ "$base" != "$head" ]; then
    printf '\n**Full diff:** [`%s...%s`](%s/compare/%s...%s)\n' "${base:0:7}" "${head:0:7}" "$repo_url" "$base" "$head"
  fi
} >&3

[ -n "$txt_out" ] || exit 0
{
  [ -n "$title" ] && printf '%s\n\n' "$title"
  echo "$intro_txt"
  if [ ${#fork[@]} -gt 0 ]; then
    printf '\nTitanPlanner\n'
    list_changes txt "${fork[@]}"
  fi
  if [ ${#upstream[@]} -gt 0 ]; then
    printf '\nUpstream Mission Planner (%s)\n' "$upstream_count"
    list txt "${upstream[@]}"
  fi
  if [ -n "$base" ] && [ "$base" != "$head" ]; then
    printf '\nFull diff: %s/compare/%s...%s\n' "$repo_url" "$base" "$head"
  fi
} >"$txt_out"
