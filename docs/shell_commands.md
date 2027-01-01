# Shell Command Notes

## dotnet — chain commands
`&&` does NOT work in Windows cmd, but works fine in bash (which Claude Code uses here). Use `&&` normally.

## dotnet build — standard build

Build normally without the `-o` flag:
```
dotnet build code/TessynDesktop.sln
```

The app runs from `C:\Projects\Personal\Tessyn\[Publish]`, not from the build output. Therefore the build output directory (`bin\Debug\net9.0-windows10.0.17763.0\`) should not be locked during builds.

If the app is accidentally launched directly from `bin\Debug\net9.0\`, a warning icon (⚠) appears in the title bar and self-update is disabled for that session.

Do NOT use the `Tempcmx-build` folder — it is deprecated. Do NOT use `-o` to redirect build output — the self-update mechanism looks for builds in `bin/Debug/net9.0/`.

## Avalonia — compiled bindings in DataTemplates
`x:DataType` on a `DataTemplate` or `TreeDataTemplate` inside a control's `DataTemplates` collection does NOT correctly scope compiled bindings — Avalonia resolves `{Binding X}` against the outer control's `x:DataType` instead of the template's type, returning null silently.

**Fix:** add `x:CompileBindings="False"` to each such template. This overrides the project-level `AvaloniaUseCompiledBindingsByDefault=true` for that scope and uses runtime reflection binding, which correctly uses the item's actual runtime type.

## git add — CRLF files with core.autocrlf=input

When `core.autocrlf=input` is set, `git add` refuses to stage files with CRLF line endings (error: "CRLF would be replaced by LF"). New files written by the Write tool on Windows have CRLF.

**Fix:** use `git -c core.safecrlf=false add <file>` to stage without the safety check.

**DO NOT** try to convert line endings with PowerShell via bash — backtick escaping in `-replace` patterns gets mangled by bash, corrupting file content.

## Editing source files with scripts (Git Bash and PowerShell)
Large heredocs (`cat > file <<'EOF'`) and `python - <<'PY'` blocks that contain nested quotes, `'''` or C# raw string literals (`"""`) fail with "unexpected EOF while looking for matching quote", and nothing is executed.

**Fix:** write the script or the file with the Write tool (a `.py` file in `%TEMP%`, run with `python <path>`), then run it. Python's text mode reads CRLF files as LF and writes LF back; git normalizes line endings (`core.autocrlf=true` here), so this causes no diff churn. Match tab counts exactly when replacing code (a missed tab fails the `assert old in s` check, which is a good thing).

## sed -i in Git Bash strips CRLF
In Git Bash, `sed -i` on a CRLF file (for example `docs/requirements/*.md`, `docs/todo.md`) rewrites the whole file with LF endings; `file <path>` no longer says "with CRLF line terminators".

**Fix:** use the Edit tool for docs edits. If it already happened to a file that was all CRLF before, `sed -i -b 's/$/\r/' <file>` restores it; check with `file` and `git diff --stat`.

## Windows paths inside a Python heredoc run from Git Bash
A `python - <<'EOF'` (or `cat > x.py <<'EOF'`) script whose string literals hold Windows paths with doubled backslashes (`%LOCALAPPDATA%\\Programs\\...`) arrived with single backslashes, so `\b` (as in `\bin`) became a backspace and the script's `assert old in s` failed after the earlier replacements had already been written.

**Fix:** for any docs or code edit with Windows paths, use the Edit tool; for a script, write it with the Write tool and run `python -I <path>`.

## Python edit scripts through a bash heredoc: backslash escapes and quotes
In a `python - <<'PY'` block run through the Bash tool, a C# `\n` in a Python string literal arrived as a real line feed, so the `assert old in s` check failed; a long heredoc with quotes can also end with "unexpected EOF". **Fix:** write the script with the Write tool (or build the backslash with `chr(92)`), then run `python <path>`. Prefer the Edit tool for one-line changes in CRLF files; `sed -i` on line 1 of an LF file leaves one CRLF line.

## Bash tool: Python heredocs with quotes or backslashes (again, 2026-11-25)
`python - <<'EOF'` / `cat <<'EOF'` blocks that contain C# with `'\'`, `'''` or many quotes failed with "unexpected EOF while looking for matching quote" (nothing ran), and in a block that did run `['\', '/']` lost a backslash. **Fix:** write the script with the Write tool into %TEMP% and run `python <file>`; for a one-line change use the Edit tool.

## PowerShell: `git commit -F -` with a here-string pipes nothing (2026-11-26)
`git commit -q -F - @'...'@` in the PowerShell tool passed the here-string as path arguments ("pathspec ... did not match any file"), nothing was committed. **Fix:** write the message to a file (`[IO.File]::WriteAllText($f, $msg)`) and run `git commit -F $f`, or use `git commit -m @'...'@`.

## PowerShell 5.1: `Set-Content -Encoding utf8` puts a BOM into the commit subject (2026-12-04)
A message file written with `Set-Content -Encoding utf8` starts with a UTF-8 BOM, and `git commit -F` keeps it as the first character of the subject (`﻿Merge ...`). **Fix:** write the file without a BOM: `[IO.File]::WriteAllText($f, $text, (New-Object System.Text.UTF8Encoding $false))`. A commit that already has one: amend it the same way, while it is still unpushed.

## `git merge -F -` does not read stdin (2026-12-07)
`git merge --no-ff <branch> -F - <<'EOF' ... EOF` in Git Bash failed with "error: could not read file '-'" and merged nothing (`git commit -F -` does read stdin; `git merge -F` does not). **Fix:** write the message to a file with the Write tool (no BOM) and run `git merge --no-ff <branch> -F <file>`.

## Bash tool hangs on simple `cd ...; ls` / `grep -r` in this tree (2026-11-26)
Plain Bash calls (`cd /c/Projects/...; ls`, `grep -o ... | sort -u`) did not finish within 120 s and were moved to the background, several times in a row. **Fix:** use the PowerShell tool or the Grep/Glob tools for listing and searching.

## Git Bash: `tail -6 a b` with two files fails (2027-01-01)
`tail: option used in invalid context -- 6`. **Fix:** use `tail -n 6 a b`.
