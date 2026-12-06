# QueryDesk Privacy Policy

_Last updated: 6 December 2026_

QueryDesk is a desktop SQL client published by Rudra Softtech. This policy explains what information QueryDesk handles and where it goes.

## Summary

QueryDesk does not collect, sell or share your information. It has no telemetry, analytics, advertising or crash reporting, and it never sends anything to Rudra Softtech or any other third party.

## Information QueryDesk handles

To connect to your databases, QueryDesk handles:

- **Connection details** that you enter: server name, database, authentication type, user name and password.
- **Your queries and results.** This includes query text you type and data returned by your servers.
- **App settings and workspace**, such as theme, open tabs and unsaved query text, so your work is restored the next time you open the app.

## Where it is stored

Everything is stored only on your own computer, in your Windows user profile (`%APPDATA%\QueryDesk`):

- `connections.json`: saved connections. Passwords are encrypted with the Windows Data Protection API (DPAPI), so only your Windows account on that computer can decrypt them.
- `settings.json` and `workspace.json`: app settings and open tabs.

Query results are held in memory while the app is open. They are written to disk only when you choose to save or export them.

## Where it is sent

QueryDesk connects only to the database servers you configure, such as SQL Server or Azure SQL Database. Your credentials and queries are sent to those servers to sign in and run your queries, using the encryption settings you choose for each connection. QueryDesk makes no other network connections.

## Removing your data

You can delete a saved connection inside the app. To remove all QueryDesk data, uninstall the app and delete the `%APPDATA%\QueryDesk` folder.

## Children

QueryDesk is a developer tool and is not directed at children.

## Changes

If this policy changes, the updated version will be published at this address with a new "Last updated" date.

## Contact

For questions about this policy, open an issue at <https://github.com/rudrasofttech/QueryDesk/issues> or contact Rudra Softtech through <https://rudrasofttech.com>.
