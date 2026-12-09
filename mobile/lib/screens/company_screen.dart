import 'package:material_ui/material_ui.dart';

import '../widgets/common.dart';

class CompanyScreen extends StatelessWidget {
  const CompanyScreen({super.key});
  @override
  Widget build(BuildContext context) {
    final s = SessionScope.of(context);
    final companies = s.me?.companies ?? const [];
    return Scaffold(
      appBar: AppBar(title: const Text('Select a company'), actions: [
        IconButton(tooltip: 'Sign out', icon: const Icon(Icons.logout), onPressed: () => s.signOut()),
      ]),
      body: companies.isEmpty
          ? const EmptyState(icon: Icons.business, title: 'You do not have access to any company yet.', message: 'Ask an administrator to give you access.')
          : ListView(children: [
              for (final c in companies)
                ListTile(
                  leading: const Icon(Icons.business),
                  title: Text(c.name),
                  subtitle: Text('${c.code} · ${c.allBranches ? 'All branches' : 'Selected branches'}'),
                  onTap: () => s.selectCompany(c),
                ),
            ]),
    );
  }
}
