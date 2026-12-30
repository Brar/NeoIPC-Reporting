#!/usr/bin/env Rscript
#
# Extracts the metadata block from a serializeJSON-wrapped neoipcr
# reference dataset and writes it to a separate file as plain JSON.
#
# Invoked by the NeoIPC.Reporting service when an admin uploads a
# reference dataset, so the service can index it by the filter set
# that shaped it without reimplementing R's unserializeJSON in C#.
#
# Usage:
#   Rscript --vanilla extract-reference-data-metadata.R \
#     --in <serialized-dataset.json> \
#     --out <metadata.json>

# Only jsonlite is needed: the dataset is decoded with jsonlite::unserializeJSON
# and its metadata block re-emitted as plain JSON below. neoipcr is deliberately
# NOT loaded — a plain library(neoipcr) fails in the workspace/dev container
# (where neoipcr is load_all-ed, not installed), and jsonlite serialises the
# metadata on its own (the dataset_options' neoipcr_dhis2_dsopt class inherits
# "list", so it needs no bespoke asJSON method).
suppressPackageStartupMessages(library(jsonlite))

args <- commandArgs(trailingOnly = TRUE)
get_arg <- function(flag) {
  i <- match(flag, args)
  if (is.na(i) || i == length(args)) {
    stop("Missing value for ", flag, call. = FALSE)
  }
  args[[i + 1L]]
}

in_path <- get_arg("--in")
out_path <- get_arg("--out")

if (!file.exists(in_path)) {
  stop("Input file not found: ", in_path, call. = FALSE)
}

dataset <- tryCatch(
  jsonlite::unserializeJSON(readLines(in_path, warn = FALSE)),
  error = function(e) {
    stop("Input is not a serializeJSON-wrapped reference dataset: ",
      conditionMessage(e), call. = FALSE)
  }
)

if (!is.list(dataset) || is.null(dataset$metadata)) {
  stop("Input does not contain a 'metadata' field; not a neoipcr reference dataset.",
    call. = FALSE)
}

metadata <- dataset$metadata

# country_filter must stay a JSON array even for a single country: auto_unbox
# collapses a length-1 vector to a scalar string, which the .NET string[] binder
# rejects. I() marks it as-is so auto_unbox leaves it an array (length 0 and >1
# already serialise as arrays).
if (!is.null(metadata$dataset_options$country_filter)) {
  metadata$dataset_options$country_filter <-
    I(as.character(metadata$dataset_options$country_filter))
}

# calculated and data_up_to are UTC instants; emit an explicit Z so .NET binds them
# unambiguously. jsonlite's POSIXt = "ISO8601" is offset-less, so .NET would otherwise
# reinterpret them in the container's local time zone. data_up_to is DHIS2's own time at the
# import, which the datasets of one import share, so it keeps its milliseconds.
if (!is.null(metadata$calculated)) {
  metadata$calculated <- format(metadata$calculated, "%Y-%m-%dT%H:%M:%SZ", tz = "UTC")
}
if (!is.null(metadata$data_up_to)) {
  metadata$data_up_to <- format(metadata$data_up_to, "%Y-%m-%dT%H:%M:%OS3Z", tz = "UTC")
}

# The dataset of a birth-weight class or gestational-age range names the tables its report
# does not print and holds NULL for them. A table that a dataset does not name at all, since
# it was written before that table existed, is not one it leaves out in this sense.
is_table <- endsWith(names(dataset), "_table")
metadata$lacks_tables <- any(vapply(dataset[is_table], is.null, logical(1)))

# Every setting that the dataset records but its birth-weight and gestational-age limits, as
# one string in which two datasets of one edition agree: by it the service finds the overall
# dataset that belongs to a class's or range's. A dataset gets none where it cannot serve as
# one or have one: without a recorded sparse-data threshold, with an open reporting period,
# with a selection of departments or trials, which neoipcr records without naming them, and
# as the unwithheld twin of a published dataset, which it refuses as a reference.
# Agreement does not prove the same patients: neoipcr records of a list of validation
# exceptions only that one was applied, and nothing in the settings tells one import from
# another. data_up_to does, so the service prefers the dataset of the same import.
metadata$comparable_settings <- local({
  settings <- unclass(metadata$dataset_options)
  comparable <- !is.null(metadata$sparse_threshold) &&
    !is.null(settings$surveillance_end_from) && !is.null(settings$surveillance_end_to) &&
    length(settings$department_filter) == 0L && length(settings$trial_filter) == 0L &&
    !identical(metadata$edition_withholding, "unwithheld")
  if (!comparable) return(NULL)
  limits <- c("birth_weight_from", "birth_weight_to", "gestational_age_from", "gestational_age_to")
  settings <- settings[setdiff(names(settings), limits)]
  settings$country_filter <- I(sort(unique(as.character(settings$country_filter)), method = "radix"))
  settings$sparse_threshold <- metadata$sparse_threshold
  settings <- settings[order(names(settings), method = "radix")]
  as.character(jsonlite::toJSON(settings, auto_unbox = TRUE,
    null = "null", na = "null", Date = "ISO8601", POSIXt = "ISO8601"))
})

# No force: the dataset_options' neoipcr_dhis2_dsopt class inherits "list" (see
# the header note), so jsonlite serialises it as its underlying list without a
# bespoke asJSON method. The remaining options mirror the shape the .NET
# extractor expects: scalars unboxed, dates ISO 8601.
# A binary connection, because R translates LF to CRLF in text mode on Windows and passing a
# path to writeLines() opens it as file(path, "w") — i.e. "wt". The container runs Linux, where
# text mode emits LF anyway, but this script is also run directly on a developer's machine and
# the JSON it writes is bound by the .NET service; the bytes must not depend on where it ran.
# In binary mode sep is written literally, so stating it is what fixes the line endings.
out_con <- file(out_path, open = "wb")
on.exit(close(out_con), add = TRUE)
writeLines(
  jsonlite::toJSON(metadata, auto_unbox = TRUE,
    null = "null", na = "null", Date = "ISO8601", POSIXt = "ISO8601"),
  out_con, sep = "\n", useBytes = TRUE)
