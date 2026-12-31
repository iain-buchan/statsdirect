# Every operation, with the same readings in other units and with a blank row

What a report says must not depend on where the decimal point is, nor on a blank cell in a row that is left out anyway. This test runs the operations of the menus as the program does, from their XML, with made up readings, and answers their questions itself. Every set of readings is given in six forms:

- as whole numbers;
- as tenths and as hundredths: every figure must be the same, or that figure times one power of ten;
- as tenths that the worksheet has worked out, 53.1 - 41.3 for 11.8: every figure must be that of the same tenths typed, to the last;
- as changes in the means of three readings, 131.4 - 128.1666… for 3.2333…, beside the same thirtieths, 97 / 30: every figure must be the same but for the unit;
- as whole numbers with a blank cell in one row: every figure must be that of the readings without the row.

Most decimals have no exact value in binary, so that means which are equal, differences that are tied and residuals that are 0 are equal, tied and 0 only but for rounding. The sets are made to have many of these: few different values, columns that do not vary, columns that depend on one another, straight lines and groups of the same readings.

```
dotnet build StatsDirectUI/StatsDirectUI.csproj -c Release
dotnet run --project tests/DecimalReadings -c Release -- [sets]
```

It makes 12 sets for each operation if it is not told how many, which takes about a minute. More sets find rarer cases: 500 were run when it was written, or as many as fit into the 20 seconds after which it leaves an operation. `dotnet run ... -- 500 3 14` runs the third of 14 parts of the operations, so that the parts can go side by side; `DECIMAL_READINGS_ONLY` holds the names of the only operations to run, and `DECIMAL_READINGS_SHOW` the number of a set of which all the figures are to be printed.

The test fails

- if a figure differs that is not in the list of expected differences in `Program.cs`, where each has its reason (limits from a simulation, the count of the missing values, the constant of a curve in the logarithm of a dose);
- if an operation stops without a message of the program's own;
- if an operation has never given a result: one whose questions are always refused has not been tested. Those that cannot be run here (they open a window or run R) are listed with the reason, and counted in the last line;
- from 100 sets on, if a choice from one of the lists of an operation has never given a figure: child growth offered three measures that never did.

`Direct.cs` asks single functions and windows, as part of a complete run or alone with `DECIMAL_READINGS_ONLY=direct`:

- readings that were typed are never changed (among them the reference data of NIST and Wilkinson's), and those that were worked out become the numbers that decimal arithmetic gives;
- the rule of Extract, against the rule worked out here for true, false and not known;
- the limits of the groups that Categorise offers, and the groups of age against their names;
- the windows of Extract, Categorise and Text to Numbers themselves, which the operations above leave out;
- that the columns of a table keep their rows if a cell is blank, also the first one, that a column whose results are written beside it does so too, and that a question is matched to one that was asked before it;
- child growth against the published method, for every measure and standard, for children who were born early, and for the example of the Help.

Search and Replace (Advanced) changes an open worksheet: tests/Learning runs it on one (`search-replace`).

`Host.cs` stands in for the program's windows: it gives each question columns that suit it, and takes them through the program's own checks.
