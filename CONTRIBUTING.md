# Contributing

Bug reports, ideas and changes are welcome.

- **Something does not work:** look at [troubleshooting](https://xstiff.github.io/afterglow/guide.html#help) first, then open an issue.
- **A larger change:** open an issue before you start, so we can agree on it.

## Before you send a change

Run the tests for the parts you changed:

    node panel/test.mjs
    node firmware/test.mjs
    dotnet run --project tv/test

The colour calculation exists twice, in `panel/leds.mjs` and `firmware/afterglow.h`. Change both; the firmware test compares them.
Say in the pull request what you tried on real hardware and what you did not.

## Licence of your changes

Afterglow is free for non-commercial use, and commercial use needs permission. By sending a change you confirm that:

- you wrote it, or are allowed to share it under these terms, and
- it may be used under Afterglow's [licence](LICENSE.md), and the owner of this repository (xstiff) may also license it to
  others under different terms, including commercial ones.

You keep the copyright to your work. Do not copy code from WLED, HyperTizen or other projects whose licence does not allow this.
