# Release notes

One file per release, named for its version without the "v": `4.0.0.md`, `4.0.1.md`, `4.1.0-beta1.md`.
Write and commit it on main before running the release (Actions > Release > Run workflow on main, or
`gh workflow run release.yml --ref main -f version=4.1.0`), which tags the release itself. The release workflow
checks for the file first and stops straight away when it's missing, so a release never goes out with empty notes.

## The file

```markdown
# The works

One or two sentences on what this release is about.

## New
- **AirPlay**: what it does, in a line

## Better
- **Capture**: what changed

## Fixed
- What was wrong, now right
```

- The first line, `# Title`, becomes the release's name on GitHub: "Notcho 4.0.0: The works". Leave it out and
  the release is just "Notcho 4.0.0".
- Everything after it is the release's notes, as GitHub markdown. Use only the sections that have something in them.
- This is what Notcho's update window shows. Someone more than one version behind sees the notes of every
  release they missed, newest first.

## Fixing notes after a release

Notcho reads the notes from GitHub each time it checks, so editing a published release fixes them for
everyone straight away:

```sh
scripts/release-notes.sh 4.0.0
```

This updates the release's name and notes from `release-notes/4.0.0.md`.
