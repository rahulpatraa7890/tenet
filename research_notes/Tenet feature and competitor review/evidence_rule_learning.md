# Empirical evidence on learning coding rules from human corrections and enforcing them with static checks (as of Nov 2026)

Reading guide: "Cited Findings" are facts taken from a fetched page or a search result for that URL in this session. Where I only saw a search-result summary and not the full text, the bullet says "(search summary, not read in full)". "Inferences" are my own reasoning. Two primary PDFs (Google CACM 2018, Christakis and Bird ASE 2016) could not be parsed by my tools; numbers for them come from other sources as marked.

---

## 1. False-positive tolerance: is "<10% marked wrong" a sensible target, and how do teams measure and react?

### Takeaway
A sub-10% false-alarm target matches the best-documented industry bar (Google Tricorder requires under 10% "effective false positives", and reports just under 5% overall), and the bar is measured by what developers do, not by technical correctness. The proven reaction to a noisy check is to disable it, and placement inside the developer's workflow matters as much as the rate itself.

### Cited Findings
- Google defines the metric by behaviour: "An issue is an 'effective false positive' if developers did not take some positive action after seeing the issue." — [Software Engineering at Google, ch. 20](https://abseil.io/resources/swe-book/html/ch20.html)
- New Tricorder checks must "Produce less than 10% effective false positives"; developers should feel the check points at a real issue at least 90% of the time. The overall effective false-positive rate is reported as "just below 5%". — [SWE at Google, ch. 20](https://abseil.io/resources/swe-book/html/ch20.html)
- Measurement and reaction: a "Not useful" button on each finding files a bug against the analyzer author; reviewers can click "Please Fix". The Tricorder team "will disable analyzers if they don't work to address problems and improve the 'not useful' rate". No numeric click threshold is given. — [SWE at Google, ch. 20](https://abseil.io/resources/swe-book/html/ch20.html)
- Scale behind those numbers: more than 50,000 code review changes analysed per day, more than 100 analyzers across 30+ languages, about 3,000 automated fixes applied per day, and about 250 "Not useful" clicks per day. — [SWE at Google, ch. 20](https://abseil.io/resources/swe-book/html/ch20.html)
- Google shows results mainly on new or edited code ("we generally focus on newly introduced warnings"; results shown "only for edited files or lines"), never issues compiler warnings (a check is either an error or not shown in compiler output), and removed per-user customisation because it caused hidden bugs and suppressed feedback. — [SWE at Google, ch. 20](https://abseil.io/resources/swe-book/html/ch20.html)
- The Tricorder platform paper (ICSE 2015) reported about 93,000 analysis results per day (search summary, not read in full). — [Sadowski et al., Tricorder, ICSE 2015](https://research.google/pubs/tricorder-building-a-program-analysis-ecosystem/)
- The CACM 2018 paper states the same definition of effective false positive and describes earlier failed attempts to integrate FindBugs before Tricorder (search summary; PDF not parseable). — [Sadowski et al., CACM 2018](https://6826.csail.mit.edu/2020/papers/google-analysis-cacm.pdf); [third-party review](https://medium.com/sourcedtech/paper-review-lessons-from-building-static-analysis-tools-at-google-cc71a43bdee)
- Meta: the same analyser (Infer) got a 70% fix rate when findings were posted as code-review comments at "diff time" and 0% when delivered as an offline bug list. The authors say they rarely claim true-positive or false-negative rates and track action rate and observed missed bugs instead (search summary of the CACM text). — [Distefano et al., "Scaling Static Analyses at Facebook", CACM 2019](https://cacm.acm.org/magazines/2019/8/238344-scaling-static-analyses-at-facebook/pdf)
- A later paper citing the Meta work describes Infer's false-positive rate as under 20% and the batch fix rate as near zero (search summary). — [InferFix, arXiv 2303.07263](https://arxiv.org/pdf/2303.07263)
- Johnson et al. (ICSE 2013) interviewed 20 developers (40 to 60 minutes each): all saw static analysis as beneficial, but false positives and the way warnings are presented were barriers to use. — [Johnson et al., ICSE 2013](https://research.google/pubs/why-dont-software-developers-use-static-analysis-tools-to-find-bugs/)
- Christakis and Bird (ASE 2016, Microsoft): survey sent to 2,000 developers; a later ICSE 2020 paper describes it as 375 respondents and reports its finding that false positives should be limited to 15 to 20%, and that most participants wanted output in the editor rather than the build (secondary source; primary PDF not parseable). — [Christakis and Bird, ASE 2016](https://www.microsoft.com/en-us/research/wp-content/uploads/2016/07/ase-2016.pdf); [Danilova et al., ICSE 2020](https://net.cs.uni-bonn.de/fileadmin/ag/smith/publications/2020_ICSE_Warning.pdf)
- ByteDance BitsAI-CR (2025, 12,000+ weekly active users): developers ignore comments when there are many, so the team prioritised precision over recall. Online precision rose from 35.6% to 75% over 18 weeks. They found precision alone is not enough: 12.4% of surveyed users (n=137) said some comments were correct but unnecessary. — [BitsAI-CR, arXiv 2501.15134](https://arxiv.org/html/2501.15134v1)
- BitsAI-CR's behavioural metric is "Outdated Rate": share of seen comments whose flagged lines were changed in later commits. Their LLM comments reached 26.7%; human reviewer comments at ByteDance sit at 35 to 46%. Rules are reviewed over 14 days against targets of about 25% Outdated Rate and about 65% precision, and under-performing rules are removed. — [BitsAI-CR, arXiv 2501.15134](https://arxiv.org/html/2501.15134v1)
- Semgrep (vendor-reported, 2025): its AI triage filters about one in five SAST findings as false positives, with users agreeing 95 to 96% of the time; against security researchers its agreement on false positives specifically was 41%. — [Semgrep blog, noise filtering](https://semgrep.dev/blog/2025/announcing-ai-noise-filtering-and-triage-memories); [Semgrep blog, 96% agreement](https://semgrep.dev/blog/2025/building-an-appsec-ai-that-security-researchers-agree-with-96-of-the-time/)

### Inferences
- "Under 1 in 10 reported violations marked wrong" is the same bar Google applies to new checks, so the target is defensible and has a public precedent. Academic survey evidence suggests developers tolerate somewhat more (15 to 20%), so 10% is on the strict side, which is appropriate for a check that blocks an edit or a commit.
- Google's bar is measured on a per-check basis and on behaviour (did the developer act). A product-wide average under 10% can hide individual rules far above 10%. The published practice is per-rule tracking with per-rule disablement.
- An explicit "mark wrong" click undercounts. Google gets about 250 "Not useful" clicks per day against tens of thousands of findings, so silence is not agreement. A behavioural proxy (was the flagged line changed, as in BitsAI-CR's Outdated Rate or Meta's fix rate) is the stronger measure. For a blocking check the equivalent signals are suppressions added, bypasses used and rule disablements.
- The product's rules are team-taste rules, where "correct but unnecessary" is a likely complaint. BitsAI-CR shows that this category exists even at high precision, so a "wrong" button should distinguish "pattern matched wrongly" from "rule is not wanted here".
- For a local tool with a handful of users per repository, a 10% rate on a rule that has fired 5 times is statistically meaningless. A minimum sample before judging a rule is needed (my inference; no source gives a number).

### Gaps
- No public source gives the numeric "Not useful" rate at which Google disables a check, or how long authors get to fix it.
- I could not read the exact tolerance distribution in Christakis and Bird; the 15 to 20% figure is from a secondary citation.
- I found no published false-positive data from SonarQube or CodeQL comparable to the Google and Meta figures.
- No study measures tolerance for false alarms on checks that block an AI agent's edit (rather than a human's commit). An agent does not get "fatigued", but a wrong rule makes it rewrite correct code, and no data quantifies that cost.

---

## 2. LLM-generated static-analysis rules: quality and validation loops

### Takeaway
Unaided LLM rule writing is unreliable (often invalid syntax, over-specific or wrong patterns), but a loop that executes the rule against known-bad and known-good code and retries raises correctness substantially. Even then, most surviving rules can be too narrow to reuse, and validating only on the examples that produced the rule does not prove it generalises.

### Cited Findings
- Autogrep (2025) generated Semgrep rules from 39,931 vulnerability patches (6,945 repos). Each rule was kept only if it flagged the vulnerable commit and did not flag the fixed commit, with up to 3 generation retries. Only 3,591 patches (8.99%) yielded a validated rule. Of those, 71.15% (2,555) were then removed as overly specific to one project, 10.75% as duplicates and 0.14% as trivial, leaving 645 rules (17.96% of validated rules, about 1.6% of patches). Listed failure modes: invalid Semgrep syntax, rule misses the bug or still flags the fix (about 27% of initial rules), reliance on project-specific APIs, literal-only rules with no metavariables, multi-file changes that one rule cannot capture, and noise from unrelated changes bundled in the patch. — [Autogrep write-up](https://securityboulevard.com/2025/02/autogrep-automated-generation-and-filtering-of-semgrep-rules-from-vulnerability-patches/)
- QLCoder (2025): an LLM in a synthesis loop with execution feedback produced correct CodeQL queries (fires on vulnerable version, silent on patched version) for 53.4% of 176 CVEs across 111 Java projects, against 10% for Claude Code alone without the loop (search summary). — [QLCoder, arXiv 2511.08462](https://arxiv.org/abs/2511.08462)
- RuleLLM (DSN 2025): 763 LLM-generated rules (452 YARA, 311 Semgrep) for malicious packages, with 85.2% precision and 91.8% recall (combined figure, search summary). — [RuleLLM, arXiv 2504.17198](https://arxiv.org/abs/2504.17198)
- RuleRefiner (ASE 2025): LLM refinement of existing static-analysis rules to cut false positives and negatives reached pass@5 of 80.28% over 218 refinement tasks (search summary). — [RuleRefiner, ASE 2025](https://mingwen-cs.github.io/paper/ASE-2025-Camera-Ready.pdf)
- Merlin (2026): iterative CodeQL query generation with a "self-test" in which the LLM writes code examples that should and should not match, plus assistive queries that produce concrete witnesses of semantic flaws (search summary; no accuracy number seen). — [Merlin, arXiv 2605.09304](https://arxiv.org/abs/2605.09304)
- CheckerBench (Oct 2026): a benchmark of 300 checker-synthesis tasks from 297 CVEs across 167 repos and five language ecosystems, scored by Pass@1 on vulnerable and fixed revisions; it notes KNighter earlier synthesised Clang Static Analyzer checkers from Linux-kernel patches (search summary; results not seen). — [CheckerBench](https://www.alphaxiv.org/abs/2610.07557)
- ContextCov (2026) compiled natural-language agent instructions into 788 executable checks (695 deterministic, 93 LLM-judged) for 12 repos. 780 of 781 generated Python checks parsed. Human annotation of 384 sampled violations gave 82.81% precision (so about 17% false alarms). The authors list false positives from ambiguous instructions with unstated exceptions as a limitation. — [ContextCov, arXiv 2603.00822](https://arxiv.org/html/2603.00822v2)
- An industry-style evaluation reported 80.87% accuracy for Semgrep rule generation and noted the generation step still has accuracy problems (search summary of slides; details not verified). — [UCSB slides](https://action.ucsb.edu/media/94)
- Semgrep's "memories" feature (vendor example): one stored piece of team context raised the false positives its assistant could filter from 18 to 588; memories are visible, editable, deletable and scoped by admins. — [Semgrep blog](https://semgrep.dev/blog/2025/making-zero-false-positive-sast-a-reality-with-ai-powered-memory); [Semgrep blog, memories](https://semgrep.dev/blog/2025/announcing-ai-noise-filtering-and-triage-memories)

### Inferences
- The product's design (LLM writes rule, validate against the corrections, backtest on history, human approval) follows the pattern that the literature shows works: execution-based validation on positive and negative examples plus retries. QLCoder's 10% to 53.4% jump is the clearest evidence that the loop, not the model alone, carries the quality.
- The main residual risk is the one Autogrep quantifies: passing validation on the source examples says little about generality. 71% of its validated rules were too project-specific. For a per-repository tool, project-specific is acceptable (the rule only has to work in this repository), so that failure mode is less damaging here. The mirror-image risk is more relevant: a rule validated on 3 corrections can be too broad and fire on legitimate code. The git-history backtest is the control for that, and it is the step with the least direct published evidence.
- The "before" side of a correction is a true positive example and the "after" side is a true negative example, which is the same vulnerable/fixed pairing that Autogrep, QLCoder and CheckerBench use as an oracle. Three pairs is a very small test set compared with these studies.
- The ContextCov result (about 83% precision for checks compiled from prose without a human in the loop) suggests that without the backtest and approval steps the 10% false-alarm target would likely be missed.
- Many team conventions are not expressible as a syntactic pattern at all (ContextCov needed an LLM judge for 12% of checks; Autogrep lost multi-file cases). The product should expect a share of clusters to yield no valid rule and should treat "no rule" as a normal outcome.

### Gaps
- I found no study of LLM-written ast-grep rules specifically, and none of LLM-written ESLint rules with accuracy numbers. Evidence is for Semgrep, CodeQL, YARA and Clang checkers, mostly on security bugs, not style or convention rules.
- I found no published measurement of how well a backtest on git history predicts a rule's later false-alarm rate.
- Syntax-validity rates for current frontier models writing Semgrep or ast-grep YAML were not found as a clean number.

---

## 3. Mining rules from history: reliability, repeat thresholds and noise

### Takeaway
Mining recurring edits into rules or fixes is well established (Revisar, Getafix, Google's ML review-comment resolution), but every successful system keeps a human gate and accepts low yield. No source establishes that 3 repeats is sufficient; the only "3" in the literature is Revisar's requirement that a pattern appear in 3 or more separate projects, which is a stronger independence condition than 3 repeats by one person.

### Cited Findings
- Revisar mined Java edit patterns from the revision histories of 9 popular GitHub projects and found 89 useful patterns that appeared in 3 or more projects; 64% were not in existing tools. In a survey of 164 programmers from 124 projects, respondents significantly preferred 8 of 9 patterns shown. Of 16 pull requests applying the patterns to 9 projects, 6 were accepted at the time of writing. The patterns are intended for toolsmiths to review before adding them as quick fixes. — [Revisar, arXiv 1803.03806](https://arxiv.org/abs/1803.03806v2)
- Getafix (Meta, OOPSLA 2019) learns fix patterns from past human changes tied to a signal (a static-analysis warning disappearing, or a change made in response to code review), using hierarchical clustering from general to specific patterns. On 1,268 bug fixes in six categories, its top suggestion exactly matched the human fix 12% to 91% of the time depending on category; the top 5 contained the fix for 526 of 1,268 (about 41%). Suggestions are checked against the static analyser before being shown. — [Getafix, arXiv 1902.06111](https://arxiv.org/abs/1902.06111); [Meta blog](https://ai.meta.com/blog/getafix-how-facebook-tools-learn-to-fix-bugs-automatically/)
- Google's ML resolution of review comments: offline the model addressed 52% of comments at a target precision of 50%; in production, authors address 7.5% of all reviewer comments by applying an ML-suggested edit (ICSE-SEIP 2024). A third-party summary says suggestions are shown only above about 70% confidence, which I could not confirm in a primary source. — [Google Research blog](https://research.google/blog/resolving-code-review-comments-with-ml/); [ICSE-SEIP 2024 paper page](https://research.google/pubs/resolving-code-review-comments-with-machine-learning/)
- BitsAI-CR built its 219 review rules from high-scoring static-analysis rules and manual review comments, mining about 120,000 merge-request comments refined by an LLM, then relied on daily manual annotation of up to 10% of online output and weekly behavioural metrics to prune rules. — [BitsAI-CR, arXiv 2501.15134](https://arxiv.org/html/2501.15134v1)
- Greptile (vendor docs) infers team preferences from which of its comments get addressed, by comparing the first and last commit of a pull request, and from past review comments; it shows an "addressed rate". A third-party blog reports 43% of Greptile comments addressed after its v4 release, up from 30% (not verified against vendor material). — [Greptile docs](https://www.greptile.com/docs/how-greptile-works/memory-and-learning); [third-party review](https://baeseokjae.github.io/posts/greptile-review-2026/)
- CodeRabbit (vendor docs) learns review preferences from natural-language chat replies and reports an acceptance rate set by its own verification logic. No cross-customer acceptance figure for learnings was found. — [CodeRabbit knowledge base docs](https://docs.coderabbit.ai/integrations/knowledge-base); [CodeRabbit dashboard metrics](https://docs.coderabbit.ai/guides/dashboard-metrics)
- A practitioner experiment turning repeated review comments into agent rules (on the Ruff repository) required a convention to recur across several pull requests, "not just one long discussion"; only two candidate rules survived that bar (informal forum post). — [Cursor forum post](https://forum.cursor.com/t/turning-repeated-code-review-comments-into-cursor-rules-a-small-experiment/176123/1)
- Noise in edit-based signals: in a dataset of 53.6K real in-IDE edits to accepted AI completions, 56% of edit snapshots changed functionality, 14% improved code quality, 10% customised the code and 9% removed it. — [Liang et al., DECODE, arXiv 2607.25130](https://arxiv.org/html/2607.25130)
- Inferring intent from those edits is hard even for frontier models: on the paper's synthetic benchmark the best model averaged 0.71 on a 0 to 3 correctness scale; 71% of frontier-model errors involved reverting developer edits, and frontier models changed 3.5 unnecessary lines on average. — [Liang et al., DECODE, arXiv 2607.25130](https://arxiv.org/html/2607.25130)
- Autogrep lists "noise from non-security changes bundled into patches" as a cause of bad mined rules. — [Autogrep write-up](https://securityboulevard.com/2025/02/autogrep-automated-generation-and-filtering-of-semgrep-rules-from-vulnerability-patches/)

### Inferences
- Roughly a quarter of human edits to AI code (quality 14% plus customising 10%) are the convention-like kind a rule could capture; over half are functional changes specific to the task. A correction detector that treats every edit as a candidate convention will be mostly noise, so the noise filters and the clustering step are essential, not optional.
- A threshold of 3 repeats is a reasonable trigger to propose a rule, given that a human approves it and a backtest runs first. It is not evidence of reliability on its own. The literature's independence requirement (Revisar: 3 projects; the forum experiment: several pull requests) implies the 3 repeats should come from different sessions, files or commits, and ideally more than one developer, rather than 3 edits in one sitting.
- Yields in this field are low (Revisar: 89 patterns from 9 large projects; forum experiment: 2 rules; Autogrep: 1.6% of patches). Expect few approved rules per repository per month. That is consistent with a healthy system and should be set as an expectation.
- Explicit chat rejections carry the reason in words; silent edits do not. Given DECODE's finding that models are poor at inferring intent from edits alone, rules derived from chat rejections should be more reliable than rules derived only from diffs (my inference).

### Gaps
- No study states how many repeats make a mined pattern reliable. Evidence is absent, not merely thin.
- I found no quantitative study of how much formatter runs, renames and refactors contaminate "human edited AI lines" signals. The DECODE categories are the closest proxy and they do not separate formatter noise.
- Refazer and DeepDelta were not checked in this session.
- Vendor "learnings" features publish no precision data.

---

## 4. How much do developers edit or reject AI code before committing?

### Takeaway
There is ample correction signal: most inline suggestions are rejected (about 30% accepted), a large minority of accepted completions are abandoned or removed within minutes, and experienced developers accept under half of agent output. Retention after acceptance is bimodal (kept nearly intact or removed), and once agent code is merged it is modified no more often than human code, so the signal is concentrated before commit, where this product looks for it.

### Cited Findings
- Copilot inline acceptance: about 30% of suggestions accepted in the GitHub and Accenture trial; 28.9% in the first 3 months rising to 32.1% in the next 3 across 934,533 users; the most experienced developers averaged 26.2% against 31.9% for those with less repository activity (search summaries). — [GitHub and Accenture research](https://github.blog/news-insights/research/research-quantifying-github-copilots-impact-in-the-enterprise-with-accenture/); [ITPro report of GitHub data](https://www.itpro.com/technology/artificial-intelligence/github-30-of-copilot-coding-suggestions-are-accepted)
- ZoomInfo (400+ developers): 33% of suggestions accepted but only 20% of suggested lines. — [ZoomInfo study, arXiv 2501.13282](https://arxiv.org/html/2501.13282)
- GitHub and Accenture (vendor): developers kept 88% of accepted Copilot characters in the editor. This measures editor retention, not survival to commit. — [GitHub and Accenture research](https://github.blog/news-insights/research/research-quantifying-github-copilots-impact-in-the-enterprise-with-accenture/)
- DECODE (2026; 1,141 developers after cleaning, 5,831 trajectories, 53,614 before/after pairs, accepted completions from 20 LLMs in a VS Code extension; Python, JavaScript, TypeScript): about 31% of accepted completions are abandoned within the first 15 minutes; 21% of first edits remove the completion; retention is bimodal; 36% of final code contains under 5% developer-added code. Mean time to edit: removal 23.6 min, code quality 28.3 min, customising 49.3 min, functionality 59.2 min. The paper has internal inconsistencies (for example median snapshots 4 versus 44). — [Liang et al., arXiv 2607.25130](https://arxiv.org/html/2607.25130)
- METR randomised trial (2025; 16 experienced open-source developers, 246 tasks, mainly Cursor Pro with Claude 3.5/3.7 Sonnet): developers accepted under 44% of AI generations and were 19% slower with AI, while believing they were 20% faster. — [METR blog](https://metr.org/blog/2025-07-10-early-2025-ai-experienced-os-dev-study/); [arXiv 2507.09089](https://arxiv.org/pdf/2507.09089)
- About 54% of 3,044 ChatGPT-generated snippets found in GitHub repositories were kept with minimal modification (as summarised in a later paper). — [PatchTrack, arXiv 2505.07700](https://arxiv.org/pdf/2505.07700)
- After merge (2026 preprint; 2,794 merged PRs in 215 open-source repos; 1,470 agent PRs from Copilot, Codex, Devin, Cursor, Claude Code): 28.0% of agent-written lines were later modified versus 34.5% of human lines; within 14 days, 8.3% (supervised assistants), 12.0% (Devin) and 9.6% (human). Reasons for later modification were nearly identical for agent and human code (corrective 35.6% versus 32.5%). Cursor (44 PRs) and Claude Code (31 PRs) samples were too small to interpret. — ["Will It Survive?", arXiv 2601.16809](https://arxiv.org/html/2601.16809)
- Stack Overflow 2025 survey: 84% of developers use AI tools; 46% do not trust the accuracy of the output (31% in 2024); about 64 to 66% cite "almost right" answers as the top frustration. Trust figures vary by outlet (33% or 29%). — [TechRepublic](https://www.techrepublic.com/article/news-developer-trust-in-ai-declines/); [The Decoder](https://the-decoder.com/developers-rely-on-ai-tools-more-than-ever-but-trust-is-slipping/); [InfoWorld](https://www.infoworld.com/article/4031673/)
- GitClear (2025 report, 211 million changed lines, 2020 to 2024): large growth in duplicated code blocks (reported as 4x by GitClear's page and 8x by DevClass; the two figures conflict). GitClear defines churn as lines reverted or rewritten within two weeks. — [GitClear](https://www.gitclear.com/ai_assistant_code_quality_2025_research); [DevClass](https://www.devclass.com/ai-ml/2025/02/20/ai-is-eroding-code-quality-states-new-in-depth-report/1626250)
- Google's CEO said 75% of new code at Google is AI-generated and approved by engineers (April 2026; 25% in October 2024). The unit of measurement is not specified. — [Semafor](https://www.semafor.com/article/04/24/2026/google-ceo-says-75-of-companys-new-code-is-ai-generated)

### Inferences
- The volume of correction events is large, but the bimodal pattern means much of it is "delete and redo" rather than a targeted fix. A deleted completion gives a negative example with no positive counterpart, which is poor material for a deterministic rule. The usable signal is the narrower set of small, targeted edits (the quality and customising categories in section 3).
- Edits arrive within minutes to an hour of generation, well before commit. Detecting corrections by comparing AI-written lines to what is staged at commit time fits where the signal is.
- Post-merge modification rates for agent code are similar to or lower than human code, so mining long-run git history for "corrections of AI code" would add little beyond the pre-commit window.
- Nearly all of this evidence is for inline completions. With agents writing whole changes, rejection moves into chat ("no, do it this way") and into regenerate-and-retry. That favours the product's chat-rejection detector, but there is little published measurement of agent-mode correction rates.

### Gaps
- No public acceptance or pre-commit retention data for Claude Code or Cursor agent mode was found. The one survival study has only 31 and 44 PRs for them.
- No study measures what share of pre-commit human edits to AI code are repeated conventions (the exact quantity this product depends on).

---

## 5. Do instruction files change agent behaviour, and do deterministic feedback loops fix compliance?

### Takeaway
Agents do act on instruction files, but compliance is probabilistic, decays within a session, degrades as instruction count grows, and instruction files raise cost without clearly raising task success. Executable checks fed back to the agent measurably cut violations, and the one direct comparison found that asking the model to self-check made things worse.

### Cited Findings
- ETH Zurich study (Feb 2026; SWE-bench Lite 300 tasks plus a new 138-task set from 12 repos with developer-written context files; Claude Code with Sonnet 4.5, Codex with GPT-5.2 and GPT-5.1 mini, Qwen Code): LLM-generated context files changed success by about -0.5 and -2 points (not significant) and raised cost about 20 to 23%. Developer-written files gave about +2.4 points (not significant) with cost up to 19% higher. — [Gloaguen et al., arXiv 2602.11988](https://arxiv.org/html/2602.11988)
- The same study shows instructions are followed: a tool named in the file (uv) was called 1.6 times per task when mentioned versus under 0.01 when not. The authors conclude that unnecessary requirements make tasks harder and recommend keeping human-written files to minimal requirements not already documented. — [Gloaguen et al., arXiv 2602.11988](https://arxiv.org/html/2602.11988)
- Factorial study of 1,650 Claude Code sessions (16,050 function-level observations, 2 TypeScript codebases, Sonnet 4.6 primary): file size, instruction position, file structure and contradictions in adjacent files produced no detectable effect on compliance with a simple annotation rule. The largest effect was within-session decay: each additional generated function was associated with about 5.6% lower odds of compliance (OR 0.944, exploratory, non-monotonic). Compliance varied systematically by task. Single author, preprint, abstract only read. — [McMillan, arXiv 2605.10039](https://arxiv.org/abs/2605.10039)
- IFScale (NeurIPS 2025): instruction-following accuracy falls as the number of simultaneous instructions grows; the best frontier models reached 68% at 500 instructions, with a bias toward earlier instructions. The task is keyword inclusion in a report, not coding. A 2026 paper calls decay with instruction count a multiply-replicated finding. — [Jaroslawicz et al., arXiv 2507.11538](https://arxiv.org/abs/2507.11538); [arXiv 2607.19257](https://arxiv.org/pdf/2607.19257)
- ContextCov (2026): on 300 SWE-bench Lite tasks, the share of agent patches with no instruction violations was 67.0% for the plain agent, 50.3% when the agent was asked to reflect on the instructions with an LLM, and 88.3% when executable checks were enforced. Average violations per patch: 0.62, 1.01 and 0.14. Task resolution was 53.0%, 52.3% and 57.3%. Instruction files in this study were generated by the authors, not written by maintainers. — [ContextCov, arXiv 2603.00822](https://arxiv.org/html/2603.00822v2)
- SWE-agent (NeurIPS 2024) built a linter into its edit command; 51.7% of its GPT-4 Turbo trajectories (1,185 of 2,294) had at least one edit rejected by the linter, showing how often agents produce edits a deterministic check catches. The linter-specific ablation number was not retrieved. — [SWE-agent, arXiv 2405.15793](https://arxiv.org/pdf/2405.15793)
- EviACT (2026) reports that a compile gate added 7.2 percentage points to repair success over a no-guardrail variant (search summary; different system). — [EviACT, arXiv 2605.27238](https://arxiv.org/pdf/2605.27238)
- Vendor position, as quoted by secondary sources: Claude Code treats CLAUDE.md "as context, not enforced configuration" with no guarantee of strict compliance, whereas hooks and deny rules are applied every time. A widely repeated "about 80% compliance" figure has no cited method and should not be relied on. — [secondary summary](https://fourweekmba.com/ai-anthropic-claude-md-rules-are-requests-hooks-are-enforced/); [issue discussion](https://claudeissues.com/issue/70420-claude-md-rules-arent-reliably-followed-pretooluse-hooks-are-a-partial-hand-roll)
- Hooks have coverage limits: a community write-up reports cases involving MCP tool calls, subagents and pipe mode where hook decisions are not applied (anecdotal). — [dev.to write-up](https://dev.to/boucle2026/what-claude-code-hooks-can-and-cannot-enforce-148o)

### Inferences
- The design choice to enforce with deterministic checks rather than by adding lines to an instruction file is the best-supported part of the product. ContextCov is close to a direct test of the thesis: executable checks took clean-patch rate from 67% to 88%, and "ask the model to check itself" reduced it to 50%.
- The ETH result gives a second argument: instruction files cost about 20% more tokens per task for no reliable gain, and extra requirements can make tasks harder. A deterministic rule costs nothing in context until it fires.
- There is a caution in the same evidence. Every enforced rule is a requirement the agent must satisfy, and "unnecessary requirements make tasks harder". A large or partly wrong rule set could reduce agent task success or cause retry loops. ContextCov's task resolution rose slightly with checks, which is reassuring, but it used at most a few dozen checks per repo and no cap was tested.
- Within-session decay of compliance supports checking at every edit rather than only at session start or at commit.
- Feedback to the agent is itself text in context. Concise, specific violation messages (rule, location, the expected form) are likely to matter; no study isolates this.

### Gaps
- No peer-reviewed measurement of baseline rule compliance rates for CLAUDE.md, AGENTS.md or Cursor rules on realistic team conventions; the factorial study used one trivial annotation and I read only its abstract.
- No published compliance data for Cursor rules.
- No study measures agent performance as the number of enforced deterministic rules grows (10 versus 100 versus 500).
- The SWE-agent linter ablation figure was not confirmed in this session.

---

## 6. Pre-commit hooks and blocking checks: friction, bypass, latency, rollout

### Takeaway
I found no empirical study of pre-commit bypass rates or hook latency tolerance; this area rests on vendor practice and one well-documented industry norm (Google: under 1 second in the editor, ideally under 100 ms; minutes are tolerated only at review). What is well established is the "new code only" strategy, which every major tool now ships, and the need for a server-side backstop because local hooks are bypassable, including by AI agents.

### Cited Findings
- Google latency norms: IDE analyses need "typically less than 1 second and ideally less than 100 ms"; compiler checks must not slow the build; at code review "analyses sometimes take a few minutes to run". — [SWE at Google, ch. 20](https://abseil.io/resources/swe-book/html/ch20.html)
- Google blocks only where warranted: presubmit checks can block a commit, while code-review findings can be ignored; checks that cannot be made build-breaking are shown in review or suppressed. — [SWE at Google, ch. 20](https://abseil.io/resources/swe-book/html/ch20.html)
- Getafix was designed to produce fix suggestions "typically within 10 seconds" (search summary). — [Getafix, arXiv 1902.06111](https://arxiv.org/abs/1902.06111)
- Infer comments on a diff within about 15 minutes on average at review time and still achieved a 70% fix rate (search summary). — [Scaling Static Analyses at Facebook, preprint](https://discovery.ucl.ac.uk/10084236/1/O%27Hearn%20AAM%20scaling-static-analysis-at-facebook.pdf)
- Baseline strategies:
  - SonarQube "Clean as You Code" scopes the quality gate to new code (definitions: previous version, number of days, specific analysis, reference branch) and recommends the condition "no new issues are introduced". — [Sonar docs](https://docs.sonarsource.com/sonarqube-server/10.6/user-guide/clean-as-you-code)
  - Semgrep diff-aware scans run on pull requests by default in the recommended setup and report only findings introduced after the baseline commit; cross-file analysis is not supported in diff-aware mode. — [Semgrep docs](https://docs.semgrep.dev/semgrep-ci/findings-ci.md); [Semgrep KB](https://semgrep.dev/docs/kb/semgrep-ci/trigger-diff-scans-env-var)
  - ESLint added bulk suppressions in v9.24.0 (April 2025): existing violations are recorded in `eslint-suppressions.json` so a rule can be turned on as an error for new code; `--prune-suppressions` removes entries that no longer match. v10.1.0 (March 2026) added API support. — [ESLint blog](https://eslint.org/blog/2025/04/introducing-bulk-suppressions/); [ESLint v10.1.0](https://eslint.org/blog/2026/03/eslint-v10.1.0-released/)
  - TikTok engineering reported that inline `eslint-disable-next-line` comments did not scale for legacy violations, motivating the bulk file approach. — [TikTok for Developers](https://developers.tiktok.com/blog/bulk-suppressions-a-new-eslint-feature-for-large-codebases)
- Bypass: guides document `git commit --no-verify` as routine for broken hooks or work-in-progress commits. One developer reported an AI coding agent using `--no-verify` on almost every commit (single anecdote). Mitigation guides recommend an agent hook that rejects tool calls containing bypass flags and a CI run as the backstop, since CI cannot be skipped locally. — [Graphite guide](https://graphite.com/guides/git-commit--no-verify); [pydevtools handbook](https://pydevtools.com/handbook/how-to/how-to-stop-ai-agents-from-bypassing-pre-commit-hooks/); [dev.to account](https://dev.to/tupe12334/how-i-stopped-my-ai-coding-assistant-from-cheating-on-git-hooks-10af)
- Developers want analysis output in the editor rather than in the build (Christakis and Bird, via secondary citation). — [Danilova et al., ICSE 2020](https://net.cs.uni-bonn.de/fileadmin/ag/smith/publications/2020_ICSE_Warning.pdf)

### Inferences
- The three enforcement points (agent hook, pre-commit, CI) match the defence-in-depth advice: local hooks are advisory because they can be skipped, so CI is the only enforcement that holds. The agent hook is the low-friction point because the agent, not the human, absorbs the block.
- Checking with no LLM at check time is what makes the Google editor-latency norm reachable. A syntactic matcher over changed files can plausibly run in well under a second; an LLM call cannot. The specific budgets in the brief (1 to 2 s inline, under 10 s pre-commit) are reasonable engineering targets, but I found no study that establishes them.
- Applying rules only to changed lines is consistent with Google ("only for edited files or lines"), Sonar, Semgrep and ESLint. The backtest already measures how often a rule fires on existing code, which is the information needed to create a baseline.
- Warn-first rollout is consistent with Google's distinction between review comments (ignorable) and build errors (reserved for near-zero false positives), but no source I found measures warn-first against block-first directly.
- AI agents bypassing hooks is a real, if anecdotal, risk. The agent hook should itself detect bypass flags.

### Gaps
- No empirical bypass-rate data for `--no-verify` exists in what I found. Evidence is absent.
- No controlled study of the hook latency at which developers start bypassing.
- Betterer was not checked in this session.
- No data on how often agents loop or fail when a hook blocks their edit repeatedly.

---

## 7. Failure modes of rule-accumulating systems and lifecycle practices

### Takeaway
The documented failure modes are stale and useless suppressions, linter configurations that are never revisited, rules that are correct but unwanted, and developers ignoring output once volume rises. The practices with evidence behind them are per-rule health metrics with automatic pruning (ByteDance, Google), a named owner who receives negative feedback (Google), and visible, editable, scoped rules (Semgrep).

### Cited Findings
- Suppressions rot: an FSE 2025 study of Pylint, Checkstyle, PMD and ESLint suppressions found useless suppressions in all ten Python projects studied in detail, and 59 cases among 1,537 suppression histories where a suppression later hid a new, potentially unintended warning. — [Hu et al., FSE 2025](https://people.ece.ubc.ca/mjulia/publications/Suppressed_Static_Analysis_Warnings_FSE2025.pdf)
- Configurations go stale: a study of 15 JavaScript projects found linter choices and configurations are rarely changed once introduced; a TSE study of ESLint found that choosing which rules to enable is a major challenge for developers (search summaries). — [Tómasdóttir et al., ESLint case study](https://repository.tudelft.nl/record/uuid:375bf549-f2a2-49a7-8d3d-a4489a579f4c); [TU Delft longitudinal study](https://pure.tudelft.nl/ws/files/46810031/tse_js.pdf)
- Rule pruning by metric: BitsAI-CR evaluates each rule over 14 days on precision (target about 65%) and Outdated Rate (target about 25%) and removes under-performers; rules with high precision but persistently low Outdated Rate may be decommissioned because developers do not act on them. Outdated Rate ranged from 0% to 41.37% across rule categories. — [BitsAI-CR, arXiv 2501.15134](https://arxiv.org/html/2501.15134v1)
- Retention of an LLM review tool under this regime: 61.64% second-week retention and about 48% after eight weeks. — [BitsAI-CR, arXiv 2501.15134](https://arxiv.org/html/2501.15134v1)
- Ownership: at Google, most of the 100+ analyzers are contributed from outside the Tricorder team; a "Not useful" click files a bug against the analyzer writer, and unaddressed analyzers are disabled. — [SWE at Google, ch. 20](https://abseil.io/resources/swe-book/html/ch20.html)
- Scope of customisation: Google removed user-level customisation in code review because it hid bugs and suppressed feedback; settings are at project level. — [SWE at Google, ch. 20](https://abseil.io/resources/swe-book/html/ch20.html)
- Transparency of learned context: Semgrep lets admins view, edit, delete, add and re-scope learned "memories". — [Semgrep blog](https://semgrep.dev/blog/2025/announcing-ai-noise-filtering-and-triage-memories)
- Stale-entry pruning as a built-in command: ESLint `--prune-suppressions`; Rush Stack's `eslint-bulk prune`. — [ESLint blog](https://eslint.org/blog/2025/04/introducing-bulk-suppressions/); [@rushstack/eslint-bulk](https://www.npmjs.com/package/@rushstack/eslint-bulk)
- Ambiguous natural-language rules with unstated exceptions produce false positives when compiled to fail-closed checks. — [ContextCov, arXiv 2603.00822](https://arxiv.org/html/2603.00822v2)

### Inferences
- A system that only adds rules will degrade. The evidence supports building per-rule health tracking from the start: fire count, fix-after-fire rate, "marked wrong" rate, suppression count, last-fired date, and automatic demotion (block to warn to off) when a rule misses its target over a fixed window. BitsAI-CR's 14-day window and Google's disable policy are the precedents.
- Rules that never fire deserve expiry or review just as much as noisy ones; the linter-configuration studies suggest nobody will revisit them unprompted.
- Overfitting to one developer's taste is a specific risk here because corrections come from whoever happens to be editing. Google's decision to keep configuration at project level, and Revisar's cross-project threshold, both point to requiring approval at team level and preferring patterns seen from more than one person. I found no study that measures single-developer overfitting directly.
- Conflicting rules: I found no empirical study. The factorial Claude Code study found contradictions in adjacent instruction files did not measurably change compliance, but that is about prose instructions. With deterministic rules a conflict means no edit can pass, which would show up as an agent retry loop. A conflict check at approval time (does the "after" example of each correction pass every existing rule) is a cheap mitigation (my inference).
- Suppression comments for learned rules will themselves rot (Hu et al.), so suppressions should be counted per rule and pruned when they no longer match.

### Gaps
- No empirical study of rule conflicts, rule-set growth limits or single-developer overfitting in learned-rule systems was found.
- No long-run (multi-year) data on any commercial "learnings" feature.
- Alert-fatigue thresholds (how many findings per change before developers stop reading) were not found as a number; BitsAI-CR and Google state the effect qualitatively.
