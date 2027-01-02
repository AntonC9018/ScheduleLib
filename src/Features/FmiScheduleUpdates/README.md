# FMI schedule updates

What the [FMI schedule update runner](../FmiScheduleImport/README.md) and the
[schedule service](../../ScheduleService/README.md) share:

- `FmiScheduleUpdater` detects changed PDFs and saves the hash checkpoint.
- `FmiScheduleImporter` builds the schedule from the three bachelor PDFs.
- `ElectiveCohorts` turns teaching sections of one course into options of its choice bloc.
