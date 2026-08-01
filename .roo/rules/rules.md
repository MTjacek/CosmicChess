# rules

When the user says "/grill-me" or asks to "grill me on this plan", refer to GrillMe.md
when the user says "/remedy" refer to the remedy.md skill

Use Context7 only after you've determined that:
- your internal knowledge is insufficient,
- the project version affects the answer,
- and official documentation is required.

Treat Context7 as an expensive operation.

do not create additional program files or solutions for testing

After a code change, use the selvedge MCP server to log the changes

Whenever you modify files or implement a feature, automatically run:
1. `git add .`
2. `git commit -m "<concise description of changes made>"`