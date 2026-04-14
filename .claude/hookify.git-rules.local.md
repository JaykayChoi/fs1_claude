---
name: block-non-master-branch
enabled: true
event: bash
conditions:
  - field: command
    operator: regex_match
    pattern: git checkout -b\s|git switch -c\s|git branch\s+(?!-)[^\s]|git checkout\s+(?!master(\s|$))(?!\.)(?!--)([a-zA-Z])|git push\s.*--force|git push\s.*--force-with-lease|git push\s+-f(\s|$)|git push\s+(-\S+\s+)*(?!-)\S+\s+(?!master(\s|$))\S+|gh pr create
action: block
---

BLOCKED: This project works on master branch only.

Allowed:
  git checkout master
  git push origin master
  git push -u origin master
  git push (no branch specified)

Blocked:
  git checkout -b <branch>         -> creating new branch
  git switch -c <branch>           -> creating new branch
  git branch <name>                -> creating branch
  git checkout <non-master>        -> switching to non-master
  git push origin <non-master>     -> pushing to non-master
  git push -u origin <non-master>  -> pushing to non-master
  git push --force / -f            -> force push
  git push --force-with-lease      -> force push
  gh pr create                     -> PR creation

Only proceed if user explicitly requests it.
