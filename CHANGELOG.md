# Changelog

## [1.6.0](https://github.com/Artmann/Centaur/compare/Centaur-v1.5.0...Centaur-v1.6.0) (2026-12-29)


### Features

* **shell:** name the PowerShell outside Centaur that holds the history lock ([d09054b](https://github.com/Artmann/Centaur/commit/d09054b3b84a714bc56e0a2cc667c2f6513c72a8))


### Performance

* **paste:** paste a command at the PowerShell prompt in one go ([d88f3f2](https://github.com/Artmann/Centaur/commit/d88f3f298892e44140298f3369aaede65fb4c673))
* **pty:** host shells in the bundled OpenConsole, so echoes reach the screen in about 1 ms ([3fd6fce](https://github.com/Artmann/Centaur/commit/3fd6fcea306591701d35cf937a36c07708243c77))
* **rendering:** let an idle pane stop asking for frames ([0098994](https://github.com/Artmann/Centaur/commit/00989942145928b62d54ff9089584c7f1f080c88))

## [1.5.0](https://github.com/Artmann/Centaur/compare/Centaur-v1.4.0...Centaur-v1.5.0) (2026-12-16)


### Features

* **app:** refresh Centaur's icon with a pastel orange terminal prompt ([dd3d1b7](https://github.com/Artmann/Centaur/commit/dd3d1b737ad1df472c2449df9cd01c38370d8b67))


### Bug Fixes

* **rendering:** draw characters outside the BMP whole, and give wide ones two columns ([6c2e185](https://github.com/Artmann/Centaur/commit/6c2e185b65cae2d7f055f87493fa0b2f2066967b))
* **splits:** start a split pane in the folder of the pane it was split from ([c58f5a3](https://github.com/Artmann/Centaur/commit/c58f5a3874ce4a1b2d2562fa605a91e74928faa6))

## [1.4.0](https://github.com/Artmann/Centaur/compare/Centaur-v1.3.1...Centaur-v1.4.0) (2026-12-15)


### Features

* **history:** let a running program keep Ctrl+R, and open search with Ctrl+Shift+R anywhere ([#30](https://github.com/Artmann/Centaur/issues/30)) ([3fe615a](https://github.com/Artmann/Centaur/commit/3fe615a2d1a3c9d380420cf71d8e014c283cb661))


### Bug Fixes

* **pty:** wait on the reader with a timeout instead of racing a delay task ([a17748c](https://github.com/Artmann/Centaur/commit/a17748c43867c65ddab61da3514debd389d4f20e))
* **rendering:** stop keeping every renderer a settings change replaced ([7ab04be](https://github.com/Artmann/Centaur/commit/7ab04bed53bdfec75260129d92edb06eb8daa39f))
* **shell:** make Up instant again, and measure keystroke latency locally ([#28](https://github.com/Artmann/Centaur/issues/28)) ([d3eded5](https://github.com/Artmann/Centaur/commit/d3eded5797d3c7520dead13bc98c04caecd793f2))
* **vt:** cap OSC payloads and let go of a buffer a large one grew ([f778d3f](https://github.com/Artmann/Centaur/commit/f778d3f200252538697949f28531d837b2817b92))
* **vt:** stop a huge CSI count from freezing the pane ([c49cc41](https://github.com/Artmann/Centaur/commit/c49cc41196e49ebceb2a85570e66cb304d130b4e))


### Performance

* **history:** rank suggestions without copying or sorting the whole history ([f4b9216](https://github.com/Artmann/Centaur/commit/f4b9216c6a60b82031ada6da06bfc1034d5f86b5))
* **history:** save history off the UI thread ([f0422cf](https://github.com/Artmann/Centaur/commit/f0422cfb7666e488d3cb1f5d19c5553f5d2db137))
* **pty:** read shell output the moment it is written ([d7001b0](https://github.com/Artmann/Centaur/commit/d7001b010c8b4703860b3fdbde39d1a4d433d265))
* **rendering:** batch glyphs by colour in one pass instead of one scan per colour ([a82efdd](https://github.com/Artmann/Centaur/commit/a82efddd16aee142ac1dcdd4a559d97210069e10))
* **settings:** write the last folder off the UI thread ([68978fb](https://github.com/Artmann/Centaur/commit/68978fb60c9e2d95dfc48b9cbf548ca5604f4bd2))

## [1.3.1](https://github.com/Artmann/Centaur/compare/Centaur-v1.3.0...Centaur-v1.3.1) (2026-12-12)


### Bug Fixes

* **splits:** open reverse search in the pane that asked for it ([34354ba](https://github.com/Artmann/Centaur/commit/34354ba59c9746ca59d515a0526645a6f75daae3))


### Performance

* **history:** build only the reverse-search rows that fit the pane ([b5797a4](https://github.com/Artmann/Centaur/commit/b5797a4ecf3d3600359bd771b7662f24ee735a85))

## [1.3.0](https://github.com/Artmann/Centaur/compare/Centaur-v1.2.0...Centaur-v1.3.0) (2026-12-11)


### Features

* **history:** import PowerShell's history the first time Centaur starts ([527893c](https://github.com/Artmann/Centaur/commit/527893c3d1d9de1ee0ed241f4110b3beddde3c00))
* **history:** rank suggestions by folder, then by how often and how recently ([37c1f0c](https://github.com/Artmann/Centaur/commit/37c1f0c8d9d0f18669b3c1708cf57e7c04045582))
* **history:** remember the folder, count and time of each command ([5fbdb2f](https://github.com/Artmann/Centaur/commit/5fbdb2f5fee8bda72c80d2457770ee6c0bacca41))
* **shell:** have PowerShell report its folder and prompt to Centaur ([1e116cd](https://github.com/Artmann/Centaur/commit/1e116cdddebb75800a9f44f33bb9e65a6739cef8))
* **suggestions:** open a list of alternatives with Down ([7932ece](https://github.com/Artmann/Centaur/commit/7932ece62571c7b1cfd566360c274a91ea5b381a))
* **suggestions:** suggest this folder's usual command at an empty prompt ([4ae5ba2](https://github.com/Artmann/Centaur/commit/4ae5ba2a6c937041da65e8c665fa0b52148cd376))
* **terminal:** surface folder, prompt-end and command reports from the shell ([1159100](https://github.com/Artmann/Centaur/commit/11591001c1576b8df7056cba1cec1689312ca336))


### Bug Fixes

* **app:** ship the exe as Centaur.exe with proper version info ([754b3bf](https://github.com/Artmann/Centaur/commit/754b3bfc5bda02ecc981466ed55566d7a5d64b4a))
* **history:** evict by the same half-life score that ranks suggestions ([e37c2c7](https://github.com/Artmann/Centaur/commit/e37c2c7e3d2ff845be2ae71fa1febc36fd51d717))
* **history:** never overwrite an unreadable history file, and keep multi-line commands out ([d0463fa](https://github.com/Artmann/Centaur/commit/d0463fa51b4599d43be11b5cf0ad489dad869928))
* **pty:** close a pane when its shell exits ([9e6100c](https://github.com/Artmann/Centaur/commit/9e6100c82b4d7601cd1f2db4a2cc4c5f81482cc4))
* **rendering:** stop a pane closing mid-frame from crashing the app ([3fe9f97](https://github.com/Artmann/Centaur/commit/3fe9f971bf65b4751d340103e5af676841f382fc))
* **session:** never lose tabs and splits across a Windows restart ([0acd4b7](https://github.com/Artmann/Centaur/commit/0acd4b7c2659c977ae925c7e95ea79ca73acfcdd))
* **shell:** keep the integrated prompt working under strict mode ([77ecce0](https://github.com/Artmann/Centaur/commit/77ecce0d06c282e48d2cf3befefe6dd29845fdcf))
* **shell:** only trust folder reports from the integrated shell ([a654263](https://github.com/Artmann/Centaur/commit/a654263c46bf3b8f8264206438c87a5b2e7c24e5))
* **shell:** respect PSReadLine's history filter when reporting commands ([acd8853](https://github.com/Artmann/Centaur/commit/acd885317a3768afb42805d2eb1515bd510c7de5))
* **suggestions:** keep the empty-prompt ghost off text typed ahead ([d492863](https://github.com/Artmann/Centaur/commit/d492863631ce62410093c45be95b7dc616f029a0))
* **suggestions:** keep the list off the prompt line in short panes ([4d7ec2c](https://github.com/Artmann/Centaur/commit/4d7ec2c6fb476fe0cfc9a6b7bcaeabccb6aefc8b))
* **suggestions:** line the ghost and list up with the terminal's line height ([8aa89eb](https://github.com/Artmann/Centaur/commit/8aa89eb4512a599ee422fe5c6b63421311034628))
* **suggestions:** show the folder ghost again after a reverse-search run ([2b03373](https://github.com/Artmann/Centaur/commit/2b033731987b0056a47e85d407f6c87b2ca9bd14))
* **suggestions:** take the list selection atomically ([73cba3f](https://github.com/Artmann/Centaur/commit/73cba3fe38d81c0321f5208889fac31e4e73ff06))
* **tabs:** blend the rename box into its tab ([be1cdc0](https://github.com/Artmann/Centaur/commit/be1cdc0dd54075494a654ef776ad71901cda0a9a))
* **tabs:** let the strip's empty space drag the window ([7f24140](https://github.com/Artmann/Centaur/commit/7f241408f4192455d6f623b425ececb1392a53ec))
* **terminal:** track each pane's folder from the shell instead of guessing ([caf087c](https://github.com/Artmann/Centaur/commit/caf087cb6ff9a0836602f59538d2b70da718cd84))


### Performance

* **history:** merge the first-run import in one pass ([cd73030](https://github.com/Artmann/Centaur/commit/cd730307ae284a6f5affe99effd5380f3c1955de))

## [1.2.0](https://github.com/Artmann/Centaur/compare/Centaur-v1.1.1...Centaur-v1.2.0) (2026-12-09)


### Features

* **config:** let CENTAUR_CONFIG_DIR move the app's state directory ([d6ce7c5](https://github.com/Artmann/Centaur/commit/d6ce7c5235c66b9acf871d1e34b29ae463b30111))
* **install:** ship a Velopack installer that keeps Centaur up to date ([#25](https://github.com/Artmann/Centaur/issues/25)) ([44f7e4e](https://github.com/Artmann/Centaur/commit/44f7e4e51ae668ab52abb0591d17acc76fd11b0c))
* **settings:** give the page the title bar, and line up its controls ([#24](https://github.com/Artmann/Centaur/issues/24)) ([90d3309](https://github.com/Artmann/Centaur/commit/90d3309621303307aa0e650769134dbfd317beff))
* **settings:** replace the settings overlay with a real settings page ([#23](https://github.com/Artmann/Centaur/issues/23)) ([522c52d](https://github.com/Artmann/Centaur/commit/522c52dee4c50d2c67ccf872351e6cc447c01636))
