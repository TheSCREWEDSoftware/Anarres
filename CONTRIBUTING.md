# Contributing to Anarres

Thanks for helping. Before opening a pull request:

1. Read [CODING_STANDARDS.md](CODING_STANDARDS.md).
2. Write commit messages following [.git_commit_template.txt](.git_commit_template.txt). To use the template:
   `git config commit.template .git_commit_template.txt`.
3. Run the tests: `test.bat` or `./test.sh`, or `dotnet run --project tests/Anarres.Core.Tests` and
   `dotnet run --project tests/Anarres.App.Tests` (the interface tests open the windows without showing them). Set
   `ANARRES_TEST_DBC` to a folder of clean 3.3.5a .dbc files to also round-trip every real file.
4. Check your changes: `check-standards.bat` on Windows or `./check-standards.sh` on Linux (use `--unpushed`
   before opening the pull request).
5. Fill in the pull request template, including the AI disclosure if AI tools were used.

## Translations

Every language except English was translated automatically, so corrections are very welcome.

- Each language is `src/Anarres.Core/i18n/<locale>.json`, named after the WoW client's locales. `enUS.json` is the
  source; the list is in `src/Anarres.Core/Localization/Languages.cs`.
- Translate the interface only. Spell names, DBC column names such as `SpellClassMask`, file names and SQL stay as
  they are.
- Keep every key and every `{{name}}`. Menu texts keep an `_` before their access key; Chinese and Korean put it in
  brackets at the end, as in `파일(_F)`. A `__` shows as one `_`, so `spell__dbc` must keep both.
- Counts have a text for each form the language needs: `one` and `other` for most; `one`, `few`, `many` and `other`
  for Russian; only `other` for Chinese and Korean. French uses `one` for 0 as well as 1. Russian `one` also covers
  21, 31 and so on, so write `{{count}}` there rather than "one".
- A new text goes into `enUS.json` and every other file. The tests say which ones are missing.
- To try a correction, put the file in an `i18n` folder beside the program and restart it.
- Once a person who speaks the language has checked it, change `LANGUAGE.TRANSLATED_BY` to say so.

`./test.sh` checks that every file has English's texts, the forms its counts need, the same `{{names}}`, the access
keys, and that the code asks only for keys `enUS.json` has.

## Contributor terms

Anarres is licensed under the GNU Affero General Public License, version 3 or later ([LICENSE](LICENSE)). Your
contribution is licensed under the same terms.

In addition, by submitting a contribution (code, documentation or other material) to the official repository, you
grant TheSCREWEDSoftware a perpetual, worldwide, non-exclusive, irrevocable, royalty-free license to use, modify,
sublicense and distribute your contribution as part of Anarres or otherwise, under any license, including commercially.
This lets the project change its license in the future without having to contact every past contributor.

You keep the copyright to your contribution, and you can use it however you like.

By submitting a contribution, you confirm that:

- it is your own work, or you have the right to submit it under these terms;
- it does not include code copied from other projects unless its license is compatible with the AGPL-3.0-or-later and
  its author is credited.
