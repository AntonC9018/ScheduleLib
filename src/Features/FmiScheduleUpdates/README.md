# FMI schedule updates

What the [FMI schedule update runner](../FmiScheduleImport/README.md) and the
[schedule service](../../ScheduleService/README.md) share:

- `FmiScheduleUpdater` detects changed PDFs and saves the hash checkpoint.
- `FmiScheduleImporter` builds the schedule from the three bachelor PDFs, and optionally reads the
  timetables with dates next to it. Of the PDFs in `GroupSources` it only takes the groups.
- `Dated` reads those: the Google Sheets of the part-time groups and the PDFs of the exams. A cell
  that it can't read is reported and the rest is kept.
- `ElectiveCohorts` turns teaching sections of one course into options of its choice bloc.
