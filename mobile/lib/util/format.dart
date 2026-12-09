import 'package:intl/intl.dart';

final _inr = NumberFormat.currency(locale: 'en_IN', symbol: '₹', decimalDigits: 2);
final _compact = NumberFormat.compactCurrency(locale: 'en_IN', symbol: '₹', decimalDigits: 1);

/// "PendingApproval" → "Pending approval": the server's status names, readable.
String statusLabel(String status) {
  final words = status.replaceAllMapped(RegExp(r'(?<=[a-z])(?=[A-Z])'), (_) => ' ').toLowerCase();
  return words.isEmpty ? status : '${words[0].toUpperCase()}${words.substring(1)}';
}

String money(num? v) => v == null ? '' : (v < 0 ? '−${_inr.format(-v)}' : _inr.format(v));
String moneyCompact(num? v) => v == null ? '' : _compact.format(v);
String day(DateTime d) => DateFormat('d MMM yyyy').format(d);
String dayTime(DateTime d) => DateFormat('d MMM yyyy, h:mm a').format(d);
String fileSize(int bytes) => bytes < 1024
    ? '$bytes B'
    : bytes < 1024 * 1024
        ? '${(bytes / 1024).toStringAsFixed(0)} KB'
        : '${(bytes / (1024 * 1024)).toStringAsFixed(1)} MB';

/// The financial year containing [today] for a company whose year starts in [startMonth] (April = 4 in India).
({DateTime from, DateTime to}) financialYearToDate(int startMonth, DateTime today) {
  final startYear = today.month >= startMonth ? today.year : today.year - 1;
  return (from: DateTime(startYear, startMonth, 1), to: DateTime(today.year, today.month, today.day));
}

({DateTime from, DateTime to}) monthToDate(DateTime today) =>
    (from: DateTime(today.year, today.month, 1), to: DateTime(today.year, today.month, today.day));
